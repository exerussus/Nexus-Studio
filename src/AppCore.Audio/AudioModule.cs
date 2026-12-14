using System.Diagnostics;
using System.Globalization;
using NexusStudio.AppCore.App;
using NexusStudio.AppCore.Native;

namespace NexusStudio.AppCore.Audio;

/// <summary>Sound as a module of <see cref="AppRunner"/>: the catalog and its clips load once and live across restarts.</summary>
public static unsafe class AudioModule
{
    public static AppModule Create() => new()
    {
        Name = "audio",
        Start = &Start,
        Update = &Update,
        Stop = &AppAudio.Stop,
    };

    /// <summary>The sound catalog (Assets/App/sounds.json) and its clips, from the app's files.</summary>
    private static void Start()
    {
        string name = AppRunner.Spec.Name;
        string dir = AppRunner.Spec.Dir;
        long t0 = Stopwatch.GetTimestamp();
        string? json = AppFiles.ReadText(dir, SoundCatalog.DefaultPath);
        if (json == null)
        {
            NxUtil.Log(name + ": no " + SoundCatalog.DefaultPath + ", no sound");
            return;
        }

        bool on = AppAudio.Start(SoundCatalog.Parse(json), path => AppFiles.Read(dir, path));
        NxAudioStats st = AppAudio.Stats();
        NxUtil.Log(name + ": sound " + (on ? "on" : "off") + ", " + AppAudio.Count + " events, " + st.Clips + " clips ("
            + (st.ClipBytes / 1024) + " KB decoded) in " + Stopwatch.GetElapsedTime(t0).TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms");
        foreach (string p in AppAudio.Problems)
        {
            NxUtil.Log(name + ": sound: " + p);
        }
    }

    private static double Update()
    {
        AppAudio.Update();
        return AppAudio.NextWake;
    }
}
