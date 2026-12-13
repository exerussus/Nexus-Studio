using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace NexusStudio.AppCore.Audio;

/// <summary>How an event sounds.</summary>
public enum SoundMode : byte
{
    /// <summary>Silent.</summary>
    Off = 0,
    /// <summary>Plays the default sound (<see cref="SoundEntry.DefaultKey"/>, or the entry marked default).</summary>
    Default = 1,
    /// <summary>Its own clips.</summary>
    Custom = 2,
}

/// <summary>Who plays it: only UI (2D) sounds today; World is the place for 3D.</summary>
public enum SoundBus : byte
{
    Ui = 0,
    World = 1,
}

/// <summary>A clip of an event and its volume correction (to even out variants without remixing them).</summary>
public readonly record struct SoundClip(string File, float Volume);

/// <summary>An event of the catalog.</summary>
public sealed class SoundEntry
{
    public const float DefaultPitchMin = 0.95f;
    public const float DefaultPitchMax = 1.05f;
    public const float DefaultCooldown = 0.05f;

    public required string Key;
    public string Title = "";
    /// <summary>When it plays (for whoever fills the catalog).</summary>
    public string When = "";
    /// <summary>The default sound that events in <see cref="SoundMode.Default"/> fall back to.</summary>
    public bool IsDefault;
    public SoundMode Mode = SoundMode.Custom;
    public string DefaultKey = "";
    public float Volume = 1;
    public float PitchMin = DefaultPitchMin;
    public float PitchMax = DefaultPitchMax;
    /// <summary>Seconds after a play during which the event stays silent (a burst of clicks is one sound).</summary>
    public float Cooldown = DefaultCooldown;
    public SoundBus Bus = SoundBus.Ui;
    public readonly List<SoundClip> Clips = new();
}

/// <summary>
/// <c>Assets/App/sounds.json</c>: the app's sound events by key, their clips (files under <see cref="ClipsRoot"/>),
/// settings, and which events the views' own actions play (<see cref="Ui"/>). The fields follow AppCore's
/// SoundSettings. The id of an event is its place in <see cref="Sounds"/>; the generated <c>Sounds</c> class holds
/// them as constants.
/// <code>
/// { "enabled": true, "masterVolume": 1, "voices": 16, "closeAfter": 2, "clipsRoot": "Assets/AppSounds",
///   "ui": { "click": "ui.tap", "popupOpened": "ui.open", "popupClosed": "ui.close", "error": "ui.error" },
///   "sounds": [
///     { "key": "ui.tap", "isDefault": true, "clips": [ { "clip": "Ui/tap.wav", "volume": 1 } ], "cooldown": 0.05 },
///     { "key": "ui.open", "mode": "default" } ] }
/// </code>
/// </summary>
public sealed class SoundCatalog
{
    public const string DefaultPath = "Assets/App/sounds.json";

    public bool Enabled = true;
    public float MasterVolume = 1;
    public int Voices = 16;
    /// <summary>Seconds of silence after which the output device closes (an open one keeps SDL's audio thread busy); 0: never.</summary>
    public float CloseAfter = 2;
    public string ClipsRoot = "Assets/AppSounds";
    public readonly List<SoundEntry> Sounds = new();
    /// <summary>The views' actions and the keys they play: click, popupOpened, popupClosed, pageShown, error, critical.</summary>
    public readonly Dictionary<string, string> Ui = new(StringComparer.Ordinal);
    /// <summary>What is wrong with the catalog; it is still used as far as it goes.</summary>
    public readonly List<string> Problems = new();

    public static readonly string[] UiActions = { "click", "popupOpened", "popupClosed", "pageShown", "error", "critical" };

    public int IndexOf(string key) => Sounds.FindIndex(s => s.Key == key);

    public static bool IsValidKey(string key)
    {
        if (key.Length == 0 || key.Length > 64)
        {
            return false;
        }

        foreach (char c in key)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '_' && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    public static SoundCatalog Parse(string json)
    {
        var cat = new SoundCatalog();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException e)
        {
            cat.Problems.Add(DefaultPath + ": " + e.Message);
            return cat;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                cat.Problems.Add(DefaultPath + ": not an object");
                return cat;
            }

            cat.Enabled = Bool(root, "enabled", true);
            cat.MasterVolume = Math.Clamp(Num(root, "masterVolume", 1), 0, 1);
            cat.Voices = (int)Math.Clamp(Num(root, "voices", 16), 1, 64);
            cat.CloseAfter = Math.Max(0, Num(root, "closeAfter", 2));
            cat.ClipsRoot = Str(root, "clipsRoot") ?? cat.ClipsRoot;
            if (root.TryGetProperty("ui", out JsonElement ui) && ui.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty p in ui.EnumerateObject())
                {
                    if (Array.IndexOf(UiActions, p.Name) < 0)
                    {
                        cat.Problems.Add("ui." + p.Name + ": unknown action (" + string.Join(", ", UiActions) + ")");
                    }
                    else if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } key)
                    {
                        cat.Ui[p.Name] = key;
                    }
                }
            }

            if (root.TryGetProperty("sounds", out JsonElement sounds) && sounds.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in sounds.EnumerateArray())
                {
                    ReadEntry(cat, e);
                }
            }
        }

        cat.Check();
        return cat;
    }

    private static void ReadEntry(SoundCatalog cat, JsonElement e)
    {
        string key = Str(e, "key") ?? "";
        if (!IsValidKey(key))
        {
            cat.Problems.Add("sound \"" + key + "\": a key is letters, digits, '.', '_' and '-', up to 64");
            return;
        }

        if (cat.IndexOf(key) >= 0)
        {
            cat.Problems.Add("sound \"" + key + "\": the key is used twice");
            return;
        }

        var s = new SoundEntry
        {
            Key = key,
            Title = Str(e, "title") ?? "",
            When = Str(e, "when") ?? "",
            IsDefault = Bool(e, "isDefault", false),
            DefaultKey = Str(e, "defaultKey") ?? "",
            Volume = Math.Clamp(Num(e, "volume", 1), 0, 1),
            PitchMin = Math.Clamp(Num(e, "pitchMin", SoundEntry.DefaultPitchMin), 0.5f, 2),
            PitchMax = Math.Clamp(Num(e, "pitchMax", SoundEntry.DefaultPitchMax), 0.5f, 2),
            Cooldown = Math.Max(0, Num(e, "cooldown", SoundEntry.DefaultCooldown)),
        };
        if (s.PitchMax < s.PitchMin)
        {
            (s.PitchMin, s.PitchMax) = (s.PitchMax, s.PitchMin);
        }

        if (e.TryGetProperty("clips", out JsonElement clips) && clips.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement c in clips.EnumerateArray())
            {
                string? file = c.ValueKind == JsonValueKind.String ? c.GetString() : Str(c, "clip");
                if (string.IsNullOrEmpty(file))
                {
                    cat.Problems.Add("sound \"" + key + "\": a clip without a file");
                    continue;
                }

                s.Clips.Add(new SoundClip(file, c.ValueKind == JsonValueKind.Object ? Math.Clamp(Num(c, "volume", 1), 0, 1) : 1));
            }
        }

        string mode = Str(e, "mode") ?? (s.Clips.Count > 0 || s.IsDefault ? "custom" : "default");
        switch (mode)
        {
            case "off":
                s.Mode = SoundMode.Off;
                break;
            case "default":
                s.Mode = SoundMode.Default;
                break;
            case "custom":
                s.Mode = SoundMode.Custom;
                break;
            default:
                cat.Problems.Add("sound \"" + key + "\": mode \"" + mode + "\" (off, default, custom)");
                break;
        }

        string bus = Str(e, "bus") ?? "ui";
        if (bus == "world")
        {
            s.Bus = SoundBus.World;
        }
        else if (bus != "ui")
        {
            cat.Problems.Add("sound \"" + key + "\": bus \"" + bus + "\" (ui, world)");
        }

        cat.Sounds.Add(s);
    }

    /// <summary>The default an event in <see cref="SoundMode.Default"/> plays: its defaultKey, else the entry marked default.</summary>
    public SoundEntry? DefaultOf(SoundEntry s)
    {
        if (s.DefaultKey.Length > 0)
        {
            int i = IndexOf(s.DefaultKey);
            return i >= 0 ? Sounds[i] : null;
        }

        return Sounds.Find(x => x.IsDefault && x != s);
    }

    private void Check()
    {
        foreach (SoundEntry s in Sounds)
        {
            if (s.Mode == SoundMode.Default)
            {
                if (s.IsDefault)
                {
                    Problems.Add("sound \"" + s.Key + "\": a default cannot play the default");
                }
                else if (DefaultOf(s) is not { } d)
                {
                    Problems.Add("sound \"" + s.Key + "\": no default sound" + (s.DefaultKey.Length > 0 ? " \"" + s.DefaultKey + "\"" : " (mark one isDefault)"));
                }
                else if (d.Mode != SoundMode.Custom)
                {
                    Problems.Add("sound \"" + s.Key + "\": its default \"" + d.Key + "\" has no clips of its own");
                }
            }
            else if (s.Mode == SoundMode.Custom && s.Clips.Count == 0)
            {
                Problems.Add("sound \"" + s.Key + "\": custom without clips");
            }
        }

        foreach ((string action, string key) in Ui)
        {
            if (IndexOf(key) < 0)
            {
                Problems.Add("ui." + action + ": no sound \"" + key + "\"");
            }
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static float Num(JsonElement e, string name, float fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : fallback;

    private static bool Bool(JsonElement e, string name, bool fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    /// <summary>The name of a key's constant in the generated <c>Sounds</c> class: "ui.tap" → UiTap.</summary>
    public static string ConstantName(string key)
    {
        var b = new System.Text.StringBuilder(key.Length);
        bool up = true;
        foreach (char c in key)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                b.Append(up ? char.ToUpper(c, CultureInfo.InvariantCulture) : c);
                up = false;
            }
            else
            {
                up = true;
            }
        }

        if (b.Length == 0 || char.IsAsciiDigit(b[0]))
        {
            b.Insert(0, '_');
        }

        return b.ToString();
    }
}
