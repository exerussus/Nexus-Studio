using System.Globalization;
using System.Text.Json.Nodes;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.AppCore.Audio;

/// <summary>
/// The module's commands for a command registry (the game bridge: <c>AudioCommands.Register(GameBridge.Commands)</c>
/// in an app built with both): what plays, playing an event by key, muting.
/// </summary>
public static class AudioCommands
{
    public static void Register(CommandRegistry r)
    {
        r.Add(new CommandSpec
        {
            Name = "audio.state",
            Summary = "Sound: on, muted, the device (open or closed after silence), voices, clips, plays",
            Flags = CommandFlags.ReadOnly,
            Handler = State,
        });
        r.Add(new CommandSpec
        {
            Name = "audio.list",
            Summary = "The sound events of the catalog: key, mode, clips",
            Flags = CommandFlags.ReadOnly,
            Handler = List,
        });
        r.Add(new CommandSpec
        {
            Name = "audio.play",
            Summary = "Play a sound event by key (as the app does: cooldown, variants, pitch)",
            Args = new[] { CommandArg.Pos("key", "the event's key (audio.list)"), CommandArg.Opt("--volume", "0..1 of its volume (1)", ArgKind.Number) },
            Handler = c =>
            {
                SoundHandle h = AppAudio.Get(c.Text("key"));
                if (!h.IsValid)
                {
                    c.Fail(Exit.BadArgs, "no sound \"" + c.Text("key") + "\" (audio.list)", Reasons.NotFound);
                    return;
                }

                long before = AppAudio.Played;
                h.Play((float)c.Number("--volume", 1));
                bool played = AppAudio.Played > before;
                c.Data["played"] = played;
                c.Out.Append(played ? "played " : "silent (off, muted, no clips or cooling down): ").Append(c.Text("key")).Append('\n');
            },
        });
        r.Add(new CommandSpec
        {
            Name = "audio.keep",
            Summary = "Keep the output device open through silence, or let it close again (measurements)",
            Args = new[] { CommandArg.Pos("state", "on | off") },
            Handler = c =>
            {
                AppAudio.KeepOpen = c.Text("state") == "on";
                c.Data["keepOpen"] = AppAudio.KeepOpen;
                c.Out.Append("keep the device open: ").Append(AppAudio.KeepOpen ? "yes" : "no").Append('\n');
            },
        });
        r.Add(new CommandSpec
        {
            Name = "audio.mute",
            Summary = "Mute or unmute (without an argument: say which)",
            Args = new[] { CommandArg.Pos("state", "on | off", required: false) },
            Handler = c =>
            {
                if (c.Has("state"))
                {
                    AppAudio.Muted = c.Text("state") == "on";
                }

                c.Data["muted"] = AppAudio.Muted;
                c.Out.Append("muted: ").Append(AppAudio.Muted ? "yes" : "no").Append('\n');
            },
        });
    }

    private static void State(CommandCall c)
    {
        NxAudioStats s = AppAudio.Stats();
        c.Data["enabled"] = AppAudio.Enabled;
        c.Data["muted"] = AppAudio.Muted;
        c.Data["masterVolume"] = AppAudio.MasterVolume;
        c.Data["events"] = AppAudio.Count;
        c.Data["deviceOpen"] = s.DeviceOpen != 0;
        c.Data["deviceOpens"] = s.Opens;
        c.Data["lastOpenMs"] = s.LastOpenMicroseconds / 1000.0;
        c.Data["voices"] = s.Voices;
        c.Data["playing"] = s.Playing;
        c.Data["clips"] = s.Clips;
        c.Data["clipBytes"] = s.ClipBytes;
        c.Data["played"] = AppAudio.Played;
        c.Data["cooled"] = AppAudio.Cooled;
        var problems = new JsonArray();
        foreach (string p in AppAudio.Problems)
        {
            problems.Add((JsonNode?)p);
        }

        c.Data["problems"] = problems;
        c.Data["problemCount"] = AppAudio.Problems.Count;
        c.Out.Append(AppAudio.Enabled ? "on" : "off").Append(AppAudio.Muted ? ", muted" : "")
            .Append("; device ").Append(s.DeviceOpen != 0 ? "open" : "closed").Append(" (opened ").Append(s.Opens).Append(" times, last in ").Append((s.LastOpenMicroseconds / 1000.0).ToString("F1", CultureInfo.InvariantCulture)).Append(" ms)")
            .Append("; ").Append(s.Playing).Append('/').Append(s.Voices).Append(" voices playing")
            .Append("; ").Append(s.Clips).Append(" clips, ").Append((s.ClipBytes / 1024).ToString(CultureInfo.InvariantCulture)).Append(" KB")
            .Append("; played ").Append(AppAudio.Played).Append(", cooled ").Append(AppAudio.Cooled).Append('\n');
        foreach (string p in AppAudio.Problems)
        {
            c.Out.Append("  ! ").Append(p).Append('\n');
        }
    }

    private static void List(CommandCall c)
    {
        SoundCatalog? cat = AppAudio.Catalog;
        var items = new JsonArray();
        if (cat != null)
        {
            for (int i = 0; i < cat.Sounds.Count; i++)
            {
                SoundEntry s = cat.Sounds[i];
                items.Add((JsonNode)new JsonObject
                {
                    ["id"] = i,
                    ["key"] = s.Key,
                    ["mode"] = s.Mode.ToString().ToLowerInvariant(),
                    ["clips"] = s.Clips.Count,
                });
                c.Out.Append(i).Append(' ').Append(s.Key).Append(" — ").Append(s.Mode.ToString().ToLowerInvariant());
                if (s.Mode == SoundMode.Custom)
                {
                    c.Out.Append(", ").Append(s.Clips.Count).Append(" clip(s)");
                }
                else if (s.Mode == SoundMode.Default && cat.DefaultOf(s) is { } d)
                {
                    c.Out.Append(" → ").Append(d.Key);
                }

                c.Out.Append('\n');
            }
        }

        c.Data["items"] = items;
    }
}
