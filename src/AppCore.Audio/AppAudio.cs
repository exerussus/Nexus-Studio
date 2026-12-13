using System;
using System.Collections.Generic;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.Audio;

/// <summary>Where sound goes: the native voices, or a stand-in in tests.</summary>
public interface ISoundOutput
{
    /// <summary>Starts the output with that many voices; false when there is no sound.</summary>
    bool Start(int voices);

    void Stop();

    /// <summary>Decodes a WAV or OGG file; 0 on failure.</summary>
    uint Load(ReadOnlySpan<byte> file);

    void Free(uint clip);

    /// <summary>Length at normal speed, seconds.</summary>
    double Length(uint clip);

    void Play(uint clip, float gain, float ratio);

    void StopAll();

    /// <summary>Voices still playing.</summary>
    int Playing();

    /// <summary>Closes the device after silence; the next sound opens it.</summary>
    void Close();

    NxAudioStats Stats();
}

/// <summary>A sound event found by key once (<see cref="AppAudio.Get"/>), played by number afterwards.</summary>
public readonly struct SoundHandle
{
    private readonly int slot;

    internal SoundHandle(int id) => slot = id + 1;

    public int Id => slot - 1;

    public bool IsValid => slot > 0;

    public void Play(float volume = 1) => AppAudio.Play(Id, volume);
}

/// <summary>
/// The app's sounds: events of <see cref="SoundCatalog"/> played by number (the generated <c>Sounds</c> constants)
/// or by a handle taken once by key.
/// <para>
/// The catalog is baked at start into flat arrays; <see cref="Play"/> allocates nothing, touches no strings and
/// uses its own xorshift: a cooldown keeps a burst of calls to one sound, variants never repeat back to back, the
/// pitch varies a little. The views' actions (a click, a popup, the error screen) play the events the catalog
/// names in <c>ui</c>, read from the core's events once per <see cref="Update"/>; the views know nothing of sound.
/// </para>
/// <para>
/// Silence costs nothing: the output device opens with the first sound and closes after
/// <see cref="SoundCatalog.CloseAfter"/> seconds without one (<see cref="NextWake"/> brings the loop back for it).
/// Disabled in the catalog, nothing is loaded and <see cref="Play"/> returns at its first check.
/// </para>
/// Main thread only.
/// </summary>
public static class AppAudio
{
    private static ISoundOutput? output;
    private static SoundCatalog? catalog;
    private static bool on;

    // per event
    private static int[] clipStart = Array.Empty<int>();
    private static int[] clipCount = Array.Empty<int>();
    private static int[] lastClip = Array.Empty<int>();
    private static float[] volume = Array.Empty<float>();
    private static float[] pitchMin = Array.Empty<float>();
    private static float[] pitchRange = Array.Empty<float>();
    private static float[] cooldown = Array.Empty<float>();
    private static double[] nextTime = Array.Empty<double>();

    // per clip of an event (events in Default mode share the default's)
    private static uint[] clips = Array.Empty<uint>();
    private static float[] clipVolume = Array.Empty<float>();
    private static double[] clipLength = Array.Empty<double>();
    private static readonly List<uint> Loaded = new();

    private static readonly int[] UiSound = new int[SoundCatalog.UiActions.Length];
    private static EventReader clicks;
    private static EventReader views;

    private static uint random = 0x9E3779B9;
    private static bool deviceOpen;
    private static double closeAt = double.PositiveInfinity;
    private static float master = 1;

    /// <summary>The time of cooldowns and of closing the device: the frame clock; tests put their own.</summary>
    public static Func<double> Clock = static () => AppFrame.Now;

    /// <summary>Sounds played and calls kept silent by a cooldown, since start.</summary>
    public static long Played { get; private set; }

    public static long Cooled { get; private set; }

    /// <summary>Started and enabled in the catalog.</summary>
    public static bool Enabled => on;

    /// <summary>Silent while true (a setting of the user); sounds already playing go on.</summary>
    public static bool Muted { get; set; }

    /// <summary>Keeps the device open through silence (measuring what an open device costs; latency tests).</summary>
    public static bool KeepOpen { get; set; }

    public static float MasterVolume
    {
        get => master;
        set => master = Math.Clamp(value, 0, 1);
    }

    /// <summary>Events of the catalog.</summary>
    public static int Count => clipCount.Length;

    public static SoundCatalog? Catalog => catalog;

    /// <summary>Catalog problems and clips that did not load, from the last start.</summary>
    public static readonly List<string> Problems = new();

    /// <summary>When the loop must run again for the module: to close the device after the silence.</summary>
    public static double NextWake => deviceOpen && !KeepOpen ? closeAt : double.PositiveInfinity;

    /// <summary>
    /// Starts the module with a catalog; <paramref name="read"/> gives a file of the app by its project path
    /// (null when missing). Without <paramref name="sound"/> the native voices are used. False when the catalog
    /// turns sound off or there is no output; <see cref="Problems"/> says what went wrong.
    /// </summary>
    public static bool Start(SoundCatalog cat, Func<string, byte[]?> read, ISoundOutput? sound = null)
    {
        Stop();
        catalog = cat;
        Problems.Clear();
        Problems.AddRange(cat.Problems);
        master = cat.MasterVolume;
        Bake(cat);
        if (!cat.Enabled)
        {
            return false;
        }

        output = sound ?? new NativeSoundOutput();
        if (!output.Start(cat.Voices))
        {
            Problems.Add("no sound output");
            output = null;
            return false;
        }

        LoadClips(cat, read);
        for (int i = 0; i < UiSound.Length; i++)
        {
            UiSound[i] = cat.Ui.TryGetValue(SoundCatalog.UiActions[i], out string? key) ? cat.IndexOf(key) : -1;
        }

        if (UiSound[0] >= 0)
        {
            clicks = Events<UiClick>.Subscribe();
        }

        if (Array.FindIndex(UiSound, 1, s => s >= 0) >= 0)
        {
            views = Events<AppViewEvent>.Subscribe();
        }

        on = true;
        return true;
    }

    /// <summary>Stops every sound, frees the clips and the output.</summary>
    public static void Stop()
    {
        if (clicks.IsValid)
        {
            Events<UiClick>.Unsubscribe(ref clicks);
        }

        if (views.IsValid)
        {
            Events<AppViewEvent>.Unsubscribe(ref views);
        }

        if (output != null)
        {
            output.StopAll();
            foreach (uint c in Loaded)
            {
                output.Free(c);
            }

            output.Stop();
        }

        Loaded.Clear();
        output = null;
        on = false;
        deviceOpen = false;
        closeAt = double.PositiveInfinity;
    }

    public static int IndexOf(string key) => catalog?.IndexOf(key) ?? -1;

    /// <summary>A handle by key, taken once (strings are not for every play); invalid for an unknown key.</summary>
    public static SoundHandle Get(string key)
    {
        int i = IndexOf(key);
        return i >= 0 ? new SoundHandle(i) : default;
    }

    /// <summary>Plays the event <paramref name="id"/> (a <c>Sounds</c> constant) at <paramref name="vol"/> of its volume.</summary>
    public static void Play(int id, float vol = 1)
    {
        if (!on || Muted || (uint)id >= (uint)clipCount.Length || clipCount[id] == 0)
        {
            return;
        }

        double now = Clock();
        if (now < nextTime[id])
        {
            Cooled++;
            return;
        }

        nextTime[id] = now + cooldown[id];
        int n = clipCount[id];
        int pick = 0;
        if (n > 1)
        {
            // a variant other than the last one
            pick = (int)(Next() % (uint)(n - 1));
            if (pick >= lastClip[id])
            {
                pick++;
            }
        }

        lastClip[id] = pick;
        int c = clipStart[id] + pick;
        float ratio = pitchMin[id] + pitchRange[id] * (Next() / (float)uint.MaxValue);
        output!.Play(clips[c], volume[id] * clipVolume[c] * vol * master, ratio);
        Played++;
        deviceOpen = true;
        closeAt = Math.Max(closeAt == double.PositiveInfinity ? 0 : closeAt, now + clipLength[c] / ratio + catalog!.CloseAfter);
    }

    public static void StopAll() => output?.StopAll();

    /// <summary>Plays the views' actions and closes the device after silence. Call once per update.</summary>
    public static void Update()
    {
        if (!on)
        {
            return;
        }

        if (clicks.IsValid)
        {
            bool clicked = false;
            foreach (ref readonly UiClick _ in Events<UiClick>.Read(clicks))
            {
                clicked = true;
            }

            if (clicked)
            {
                Play(UiSound[0]);
            }
        }

        if (views.IsValid)
        {
            foreach (ref readonly AppViewEvent e in Events<AppViewEvent>.Read(views))
            {
                int s = e.Action switch
                {
                    AppViewAction.PopupOpened => UiSound[1],
                    AppViewAction.PopupClosed => UiSound[2],
                    AppViewAction.PageShown => UiSound[3],
                    AppViewAction.ErrorShown => UiSound[4],
                    AppViewAction.CriticalShown => UiSound[5],
                    _ => -1,
                };
                if (s >= 0)
                {
                    Play(s);
                }
            }
        }

        if (deviceOpen && catalog!.CloseAfter > 0 && !KeepOpen && Clock() >= closeAt)
        {
            if (output!.Playing() == 0)
            {
                output.Close();
                deviceOpen = false;
                closeAt = double.PositiveInfinity;
            }
            else
            {
                closeAt = Clock() + 0.5;
            }
        }
    }

    public static NxAudioStats Stats() => output?.Stats() ?? default;

    private static void Bake(SoundCatalog cat)
    {
        int n = cat.Sounds.Count;
        clipStart = new int[n];
        clipCount = new int[n];
        lastClip = new int[n];
        volume = new float[n];
        pitchMin = new float[n];
        pitchRange = new float[n];
        cooldown = new float[n];
        nextTime = new double[n];
        var start = new Dictionary<SoundEntry, int>();
        int total = 0;
        foreach (SoundEntry s in cat.Sounds)
        {
            if (s.Mode == SoundMode.Custom)
            {
                start[s] = total;
                total += s.Clips.Count;
            }
        }

        clips = new uint[total];
        clipVolume = new float[total];
        clipLength = new double[total];
        for (int i = 0; i < n; i++)
        {
            SoundEntry s = cat.Sounds[i];
            SoundEntry? src = s.Mode switch
            {
                SoundMode.Custom => s,
                SoundMode.Default when cat.DefaultOf(s) is { Mode: SoundMode.Custom } d => d,
                _ => null,
            };
            volume[i] = s.Volume * (src != null && src != s ? src.Volume : 1);
            pitchMin[i] = s.PitchMin;
            pitchRange[i] = s.PitchMax - s.PitchMin;
            cooldown[i] = s.Cooldown;
            lastClip[i] = -1;
            if (src != null)
            {
                clipStart[i] = start[src];
                clipCount[i] = src.Clips.Count;
            }
        }
    }

    private static void LoadClips(SoundCatalog cat, Func<string, byte[]?> read)
    {
        var byFile = new Dictionary<string, (uint Clip, double Length)>(StringComparer.Ordinal);
        int c = 0;
        foreach (SoundEntry s in cat.Sounds)
        {
            if (s.Mode != SoundMode.Custom)
            {
                continue;
            }

            foreach (SoundClip clip in s.Clips)
            {
                if (!byFile.TryGetValue(clip.File, out var loaded))
                {
                    string path = cat.ClipsRoot.TrimEnd('/') + "/" + clip.File;
                    byte[]? bytes = read(path);
                    uint id = bytes != null ? output!.Load(bytes) : 0;
                    if (id == 0)
                    {
                        Problems.Add("sound \"" + s.Key + "\": " + path + (bytes == null ? " not found" : " is not a WAV or OGG it can read"));
                    }
                    else
                    {
                        Loaded.Add(id);
                    }

                    loaded = (id, id != 0 ? output!.Length(id) : 0);
                    byFile[clip.File] = loaded;
                }

                clips[c] = loaded.Clip;
                clipVolume[c] = clip.Volume;
                clipLength[c] = loaded.Length;
                c++;
            }
        }

        // an event whose clips all failed stays silent; one with some is fine (a missing variant only)
        for (int i = 0; i < clipCount.Length; i++)
        {
            bool any = false;
            for (int k = 0; k < clipCount[i]; k++)
            {
                any |= clips[clipStart[i] + k] != 0;
            }

            if (!any)
            {
                clipCount[i] = 0;
            }
            else
            {
                // failed variants are dropped by moving the good ones up front
                int w = clipStart[i];
                for (int k = 0; k < clipCount[i]; k++)
                {
                    int r = clipStart[i] + k;
                    if (clips[r] != 0 && w != r)
                    {
                        (clips[w], clipVolume[w], clipLength[w]) = (clips[r], clipVolume[r], clipLength[r]);
                    }

                    w += clips[r] != 0 ? 1 : 0;
                }

                clipCount[i] = w - clipStart[i];
            }
        }
    }

    private static uint Next()
    {
        uint x = random;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        random = x;
        return x;
    }
}

/// <summary>The native voices of nx_audio (a core built with NX_AUDIO=ON).</summary>
internal sealed unsafe class NativeSoundOutput : ISoundOutput
{
    public bool Start(int voices) => NxAudio.Init(voices) == 0;

    public void Stop() => NxAudio.Shutdown();

    public uint Load(ReadOnlySpan<byte> file)
    {
        fixed (byte* p = file)
        {
            return NxAudio.ClipLoad(p, (nuint)file.Length);
        }
    }

    public void Free(uint clip) => NxAudio.ClipFree(clip);

    public double Length(uint clip) => NxAudio.ClipMs(clip) / 1000.0;

    public void Play(uint clip, float gain, float ratio) => NxAudio.VoicePlay(clip, gain, ratio);

    public void StopAll() => NxAudio.StopAll();

    public int Playing() => NxAudio.Playing();

    public void Close() => NxAudio.CloseDevice();

    public NxAudioStats Stats()
    {
        NxAudioStats s;
        NxAudio.Counts(&s);
        return s;
    }
}
