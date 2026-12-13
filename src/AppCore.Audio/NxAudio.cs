using System.Runtime.InteropServices;

namespace NexusStudio.AppCore.Audio;

/// <summary>Mirror of nx_audio_stats (native/include/nx_audio.h), 48 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct NxAudioStats
{
    public int Ready;
    public int DeviceOpen;
    public int Voices;
    public int Playing;
    public int Clips;
    public int Opens;
    public long ClipBytes;
    public long Plays;
    /// <summary>How long the last opening of the device took, µs: the delay of the first sound after silence.</summary>
    public int LastOpenMicroseconds;
    public int Pad;
}

/// <summary>The native part of the module: in nx_core only when it was built with NX_AUDIO=ON.</summary>
internal static unsafe partial class NxAudio
{
    private const string Lib = "nx_core";

    [LibraryImport(Lib, EntryPoint = "nx_audio_init")]
    public static partial int Init(int voices);

    [LibraryImport(Lib, EntryPoint = "nx_audio_shutdown")]
    public static partial void Shutdown();

    [LibraryImport(Lib, EntryPoint = "nx_clip_load")]
    public static partial uint ClipLoad(byte* data, nuint size);

    [LibraryImport(Lib, EntryPoint = "nx_clip_free")]
    public static partial void ClipFree(uint clip);

    [LibraryImport(Lib, EntryPoint = "nx_clip_ms")]
    public static partial int ClipMs(uint clip);

    [LibraryImport(Lib, EntryPoint = "nx_voice_play")]
    public static partial int VoicePlay(uint clip, float gain, float ratio);

    [LibraryImport(Lib, EntryPoint = "nx_audio_stop_all")]
    public static partial void StopAll();

    [LibraryImport(Lib, EntryPoint = "nx_audio_playing")]
    public static partial int Playing();

    [LibraryImport(Lib, EntryPoint = "nx_audio_close_device")]
    public static partial void CloseDevice();

    [LibraryImport(Lib, EntryPoint = "nx_audio_counts")]
    public static partial void Counts(NxAudioStats* stats);
}
