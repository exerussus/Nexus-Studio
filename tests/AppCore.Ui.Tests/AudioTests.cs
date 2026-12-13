using System;
using System.Collections.Generic;
using NexusStudio.AppCore.Audio;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>The audio module without a device: catalog, baking, cooldowns, variants, closing after silence, allocations.</summary>
internal static class AudioTests
{
    /// <summary>Records what would be played; a clip is "playing" until <see cref="Silence"/>.</summary>
    private sealed class FakeOutput : ISoundOutput
    {
        public readonly List<(uint Clip, float Gain, float Ratio)> Plays = new(64);
        public readonly Dictionary<uint, string> Files = new();
        public int Closed;
        public bool Busy;
        private uint next = 1;

        public bool Start(int voices) => true;

        public void Stop()
        {
        }

        public uint Load(ReadOnlySpan<byte> file)
        {
            string text = System.Text.Encoding.ASCII.GetString(file);
            if (text == "bad")
            {
                return 0;
            }

            Files[next] = text;
            return next++;
        }

        public void Free(uint clip) => Files.Remove(clip);

        public double Length(uint clip) => 0.2;

        public void Play(uint clip, float gain, float ratio)
        {
            Plays.Add((clip, gain, ratio));
            Busy = true;
        }

        public void StopAll() => Busy = false;

        public int Playing() => Busy ? 1 : 0;

        public void Close() => Closed++;

        public NxAudioStats Stats() => default;

        public void Silence() => Busy = false;
    }

    private const string Catalog = """
        { "masterVolume": 0.5, "closeAfter": 2,
          "ui": { "click": "ui.tap", "popupOpened": "ui.open" },
          "sounds": [
            { "key": "ui.tap", "isDefault": true, "volume": 0.8, "cooldown": 0.05, "clips": [ { "clip": "tap.wav", "volume": 0.5 } ] },
            { "key": "ui.open", "mode": "default", "volume": 0.5 },
            { "key": "hit", "pitchMin": 1, "pitchMax": 1, "cooldown": 0, "clips": [ "a.wav", "b.wav", "c.wav", { "clip": "missing.wav" } ] },
            { "key": "off.one", "mode": "off", "clips": [ "a.wav" ] },
            { "key": "broken", "clips": [ "bad.wav" ] }
          ] }
        """;

    private static double now;

    private static FakeOutput Start(string json = Catalog)
    {
        var o = new FakeOutput();
        now = 10;
        AppAudio.Clock = static () => now;
        AppAudio.Muted = false;
        AppAudio.Start(SoundCatalog.Parse(json), path => path.EndsWith("missing.wav", StringComparison.Ordinal) ? null
            : System.Text.Encoding.ASCII.GetBytes(path.EndsWith("bad.wav", StringComparison.Ordinal) ? "bad" : path), o);
        return o;
    }

    public static void Register()
    {
        Program.Add("audio: the catalog — keys, modes, defaults, problems", () =>
        {
            SoundCatalog c = SoundCatalog.Parse(Catalog);
            Assert.True(c.Sounds.Count == 5 && c.IndexOf("hit") == 2, "five events in order");
            Assert.True(c.Sounds[1].Mode == SoundMode.Default && c.DefaultOf(c.Sounds[1])!.Key == "ui.tap", "default mode falls back to isDefault");
            Assert.True(c.Sounds[2].Clips[0] == new SoundClip("a.wav", 1), "a clip may be just a file name");
            Assert.True(c.Problems.Count == 0, "a clean catalog: " + string.Join("; ", c.Problems));
            SoundCatalog bad = SoundCatalog.Parse("""{ "ui": { "tap": "x", "click": "nope" }, "sounds": [ { "key": "a b" }, { "key": "x", "mode": "default" }, { "key": "y" , "mode": "custom" } ] }""");
            Assert.True(bad.Problems.Count == 5, "unknown action, bad key, no default, empty custom, missing ui sound: " + string.Join("; ", bad.Problems));
            Assert.True(SoundCatalog.ConstantName("ui.tap") == "UiTap" && SoundCatalog.ConstantName("9-lives") == "_9Lives", "constant names");
        });

        Program.Add("audio: play — volume chain, default clips, off, failed clips", () =>
        {
            FakeOutput o = Start();
            AppAudio.Play(AppAudio.IndexOf("ui.tap"));
            Assert.True(o.Plays.Count == 1 && Math.Abs(o.Plays[0].Gain - 0.8f * 0.5f * 0.5f) < 1e-5, "event × clip × master: " + o.Plays[0].Gain);
            Assert.True(o.Plays[0].Ratio >= 0.95f && o.Plays[0].Ratio <= 1.05f, "pitch within the range");
            now += 1;
            AppAudio.Play(AppAudio.IndexOf("ui.open"));
            Assert.True(o.Plays.Count == 2 && o.Files[o.Plays[1].Clip] == "Assets/AppSounds/tap.wav", "default mode plays the default's clip");
            Assert.True(Math.Abs(o.Plays[1].Gain - 0.5f * 0.8f * 0.5f * 0.5f) < 1e-5, "default: event × default × clip × master");
            AppAudio.Play(AppAudio.IndexOf("off.one"));
            AppAudio.Play(AppAudio.IndexOf("broken"));
            AppAudio.Play(99);
            Assert.True(o.Plays.Count == 2, "off, a clip that failed and an unknown id are silent");
            Assert.True(AppAudio.Problems.Count == 2, "a missing and an unreadable clip are reported: " + string.Join("; ", AppAudio.Problems));
            AppAudio.Muted = true;
            AppAudio.Play(AppAudio.IndexOf("hit"));
            Assert.True(o.Plays.Count == 2, "muted");
            AppAudio.Stop();
        });

        Program.Add("audio: cooldown and variants without repeats", () =>
        {
            FakeOutput o = Start();
            int tap = AppAudio.IndexOf("ui.tap");
            AppAudio.Play(tap);
            AppAudio.Play(tap);
            now += 0.04;
            AppAudio.Play(tap);
            now += 0.02;
            AppAudio.Play(tap);
            Assert.True(o.Plays.Count == 2 && AppAudio.Cooled == 2, "the burst inside 50 ms is one sound");
            o.Plays.Clear();
            int hit = AppAudio.IndexOf("hit");
            for (int i = 0; i < 300; i++)
            {
                AppAudio.Play(hit);
            }

            Assert.True(o.Plays.Count == 300, "no cooldown");
            var seen = new HashSet<uint>();
            for (int i = 1; i < o.Plays.Count; i++)
            {
                Assert.True(o.Plays[i].Clip != o.Plays[i - 1].Clip, "never the same variant twice in a row");
                seen.Add(o.Plays[i].Clip);
            }

            Assert.True(seen.Count == 3, "the three readable variants are used, the missing one is dropped");
            AppAudio.Stop();
        });

        Program.Add("audio: the device closes after silence, not while a sound plays", () =>
        {
            FakeOutput o = Start();
            Assert.True(double.IsPositiveInfinity(AppAudio.NextWake), "nothing to wake for before a sound");
            AppAudio.Play(AppAudio.IndexOf("hit"));
            Assert.True(Math.Abs(AppAudio.NextWake - (10 + 0.2 + 2)) < 1e-6, "wake at the end of the sound + closeAfter: " + AppAudio.NextWake);
            now = 12.3;
            AppAudio.Update();
            Assert.True(o.Closed == 0 && Math.Abs(AppAudio.NextWake - 12.8) < 1e-6, "still playing: look again in half a second");
            o.Silence();
            now = 12.8;
            AppAudio.Update();
            Assert.True(o.Closed == 1 && double.IsPositiveInfinity(AppAudio.NextWake), "closed, nothing more to wake for");
            AppAudio.Stop();
        });

        Program.Add("audio: Play allocates nothing", () =>
        {
            FakeOutput o = Start();
            int hit = AppAudio.IndexOf("hit");
            AppAudio.Play(hit);
            o.Plays.Clear();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++)
            {
                now += 0.01;
                AppAudio.Play(hit);
                AppAudio.Update();
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            Assert.True(bytes == 0, "0 B for 50 plays, got " + bytes);
            AppAudio.Stop();
        });
    }
}
