using System;
using System.Numerics;

namespace NexusStudio.AppCore.Ui;

/// <summary>Easing curves of <see cref="UiMotion"/> (Penner's set, as LitMotion and DOTween name them).</summary>
public enum UiEase : byte
{
    Linear,
    InQuad,
    OutQuad,
    InOutQuad,
    InCubic,
    OutCubic,
    InOutCubic,
    InSine,
    OutSine,
    InOutSine,
    InBack,
    OutBack,
    InOutBack,
    InBounce,
    OutBounce,
    InOutBounce,
    InElastic,
    OutElastic,
}

/// <summary>How a motion moves between its ends.</summary>
public enum UiMotionKind : byte
{
    /// <summary>From → to along the easing curve.</summary>
    Tween,
    /// <summary>A damped oscillation around «from» with the amplitude «to» (LitMotion's Punch).</summary>
    Punch,
    /// <summary>Damped random offsets around «from» within «to» (LitMotion's Shake).</summary>
    Shake,
}

/// <summary>How a looped motion repeats.</summary>
public enum UiLoop : byte
{
    Restart,
    Yoyo,
}

/// <summary>Receives a custom motion's values (one object can drive several motions, told apart by key).</summary>
public interface IUiMotionListener
{
    /// <summary>The value on this update (x, y; a one-dimensional motion has y = 0).</summary>
    void OnMotion(int key, float x, float y);

    /// <summary>The motion came to its end (not called when it is cancelled).</summary>
    void OnMotionEnd(int key)
    {
    }
}

/// <summary>A running motion. A default handle (or one whose motion ended) is inactive; cancelling it does nothing.</summary>
public readonly struct UiMotionHandle : IEquatable<UiMotionHandle>
{
    internal readonly int Slot;
    internal readonly int Version;

    internal UiMotionHandle(int slot, int version)
    {
        Slot = slot;
        Version = version;
    }

    /// <summary>The motion still runs (or waits for its delay).</summary>
    public bool IsActive => UiMotion.IsActive(this);

    /// <summary>Stops it where it is.</summary>
    public void Cancel() => UiMotion.Cancel(this);

    /// <summary>Jumps to its end value and ends it (the end is reported).</summary>
    public void Complete() => UiMotion.Complete(this);

    public bool Equals(UiMotionHandle other) => Slot == other.Slot && Version == other.Version;

    public override bool Equals(object? obj) => obj is UiMotionHandle h && Equals(h);

    public override int GetHashCode() => HashCode.Combine(Slot, Version);
}

/// <summary>
/// What a motion will do; built by <see cref="UiMotion.Create(float, float, float)"/>, started by one of the Bind
/// calls. A struct: building and starting allocate nothing.
/// </summary>
public struct UiMotionBuilder
{
    internal Vector2 From, To;
    internal float Duration, Delay;
    internal UiEase Ease;
    internal UiMotionKind Kind;
    internal int Loops;
    internal UiLoop LoopType;
    internal int Clock;
    internal IUiMotionListener? End;
    internal int EndKey;

    public UiMotionBuilder WithEase(UiEase ease)
    {
        Ease = ease;
        return this;
    }

    public UiMotionBuilder WithDelay(float seconds)
    {
        Delay = seconds;
        return this;
    }

    /// <summary>Runs on a clock of its own (<see cref="UiMotion.NewClock"/>): sped up, slowed down or paused with it.</summary>
    public UiMotionBuilder WithClock(int clock)
    {
        Clock = clock;
        return this;
    }

    /// <summary>Plays <paramref name="count"/> times (-1: until cancelled).</summary>
    public UiMotionBuilder WithLoops(int count, UiLoop type = UiLoop.Restart)
    {
        Loops = count;
        LoopType = type;
        return this;
    }

    /// <summary>Tells <paramref name="listener"/> when the motion comes to its end.</summary>
    public UiMotionBuilder WithOnComplete(IUiMotionListener listener, int key = 0)
    {
        End = listener;
        EndKey = key;
        return this;
    }

    /// <summary>Moves the element (style.translate, layout units).</summary>
    public UiMotionHandle BindToTranslate(UiTree t, int element) => UiMotion.Start(this, UiMotion.Target.Translate, t, element, null, 0);

    /// <summary>Scales the element (style.scale): x and y.</summary>
    public UiMotionHandle BindToScale(UiTree t, int element) => UiMotion.Start(this, UiMotion.Target.Scale, t, element, null, 0);

    /// <summary>Rotates the element (style.rotate, degrees: the x of the motion).</summary>
    public UiMotionHandle BindToRotate(UiTree t, int element) => UiMotion.Start(this, UiMotion.Target.Rotate, t, element, null, 0);

    /// <summary>Fades the element (style.opacity: the x of the motion).</summary>
    public UiMotionHandle BindToOpacity(UiTree t, int element) => UiMotion.Start(this, UiMotion.Target.Opacity, t, element, null, 0);

    /// <summary>Hands every value to <paramref name="listener"/>.</summary>
    public UiMotionHandle Bind(IUiMotionListener listener, int key = 0) => UiMotion.Start(this, UiMotion.Target.Listener, null, -1, listener, key);

    /// <summary>Runs without a target: a timer whose end is reported through <see cref="WithOnComplete"/>.</summary>
    public UiMotionHandle Run() => UiMotion.Start(this, UiMotion.Target.None, null, -1, null, 0);
}

/// <summary>
/// Motions: values that move over time onto an element's transform or opacity or into code (LitMotion's role in
/// a Unity project). One table for the process, structs and indices only: creating, running and ending motions
/// allocate nothing once the table has grown. The app loop advances them before styles and drawing and keeps
/// drawing while any runs; nothing is done when none run.
/// </summary>
public static class UiMotion
{
    internal enum Target : byte
    {
        None,
        Translate,
        Scale,
        Rotate,
        Opacity,
        Listener,
    }

    private struct Run
    {
        public Vector2 From, To;
        public float Duration, Delay, Elapsed;
        public UiEase Ease;
        public UiMotionKind Kind;
        public UiLoop LoopType;
        public Target Target;
        public int Loops, Clock, Element, Generation, Key, EndKey, Version, Dense;
        public uint Seed;
    }

    private static Run[] runs = new Run[64];
    // the slot's object references live apart from the struct (the struct stays blittable)
    private static UiTree?[] trees = new UiTree?[64];
    private static IUiMotionListener?[] listeners = new IUiMotionListener?[64];
    private static IUiMotionListener?[] ends = new IUiMotionListener?[64];
    private static int[] active = new int[64];
    private static int[] free = new int[64];
    private static int activeCount, freeCount, slotCount;
    private static float[] clockSpeed = { 1f };
    private static bool[] clockPaused = { false };
    private static int clockCount = 1;
    private static double lastTime = double.NaN;

    /// <summary>Motions running now.</summary>
    public static int Running => activeCount;

    public static UiMotionBuilder Create(float from, float to, float seconds) =>
        new() { From = new Vector2(from, 0), To = new Vector2(to, 0), Duration = seconds, Loops = 1 };

    public static UiMotionBuilder Create(Vector2 from, Vector2 to, float seconds) =>
        new() { From = from, To = to, Duration = seconds, Loops = 1 };

    /// <summary>A damped oscillation around <paramref name="start"/> with the amplitude <paramref name="strength"/>.</summary>
    public static UiMotionBuilder Punch(Vector2 start, Vector2 strength, float seconds) =>
        new() { From = start, To = strength, Duration = seconds, Loops = 1, Kind = UiMotionKind.Punch };

    /// <summary>Damped random offsets around <paramref name="start"/> within <paramref name="strength"/>.</summary>
    public static UiMotionBuilder Shake(Vector2 start, Vector2 strength, float seconds) =>
        new() { From = start, To = strength, Duration = seconds, Loops = 1, Kind = UiMotionKind.Shake };

    // ------------------------------------------------------------------ clocks

    /// <summary>A clock for motions that speed up, slow down or pause together (clock 0 is real time).</summary>
    public static int NewClock()
    {
        if (clockCount == clockSpeed.Length)
        {
            Array.Resize(ref clockSpeed, clockCount * 2);
            Array.Resize(ref clockPaused, clockCount * 2);
        }

        clockSpeed[clockCount] = 1f;
        clockPaused[clockCount] = false;
        return clockCount++;
    }

    public static void SetClockSpeed(int clock, float speed) => clockSpeed[clock] = Math.Max(0, speed);

    public static void SetClockPaused(int clock, bool paused) => clockPaused[clock] = paused;

    // ------------------------------------------------------------------ handles

    public static bool IsActive(UiMotionHandle h) => h.Version != 0 && h.Slot < slotCount && runs[h.Slot].Version == h.Version;

    public static void Cancel(UiMotionHandle h)
    {
        if (IsActive(h))
        {
            Release(h.Slot);
        }
    }

    public static void Complete(UiMotionHandle h)
    {
        if (!IsActive(h))
        {
            return;
        }

        ref Run r = ref runs[h.Slot];
        Apply(h.Slot, ref r, End(r));
        Finish(h.Slot);
    }

    /// <summary>Cancels every motion (an app restarting).</summary>
    public static void CancelAll()
    {
        while (activeCount > 0)
        {
            Release(active[activeCount - 1]);
        }

        lastTime = double.NaN;
    }

    // ------------------------------------------------------------------ running

    internal static UiMotionHandle Start(in UiMotionBuilder b, Target target, UiTree? t, int element, IUiMotionListener? listener, int key)
    {
        int slot;
        if (freeCount > 0)
        {
            slot = free[--freeCount];
        }
        else
        {
            if (slotCount == runs.Length)
            {
                Grow();
            }

            slot = slotCount++;
        }

        ref Run r = ref runs[slot];
        int version = r.Version + 1;
        if (version == 0)
        {
            version = 1;
        }

        r = new Run
        {
            From = b.From, To = b.To, Duration = Math.Max(b.Duration, 0), Delay = b.Delay, Ease = b.Ease, Kind = b.Kind,
            Loops = b.Loops == 0 ? 1 : b.Loops, LoopType = b.LoopType, Clock = b.Clock, Target = target, Element = element,
            Generation = t != null && element >= 0 ? t.Generation[element] : 0, Key = key, EndKey = b.EndKey, Version = version,
            Dense = activeCount, Seed = (uint)(slot * 2654435761u) | 1u,
        };
        trees[slot] = t;
        listeners[slot] = listener;
        ends[slot] = b.End;
        active[activeCount++] = slot;
        if (b.Delay <= 0)
        {
            Apply(slot, ref r, Value(r, 0)); // shown from the first frame, as LitMotion binds at once
        }

        return new UiMotionHandle(slot, version);
    }

    /// <summary>Moves the clock on without playing: the time until <paramref name="now"/> is skipped (a suspended app).</summary>
    public static void Hold(double now) => lastTime = now;

    /// <summary>Advances the motions to <paramref name="now"/> (seconds); true while any runs.</summary>
    public static bool Update(double now)
    {
        if (double.IsNaN(lastTime) || now < lastTime)
        {
            lastTime = now;
        }

        float dt = (float)(now - lastTime);
        lastTime = now;
        if (activeCount == 0)
        {
            return false;
        }

        // backwards: an ended motion swaps the last one into its place
        for (int k = activeCount - 1; k >= 0; k--)
        {
            if (k >= activeCount)
            {
                continue; // a listener ended others
            }

            int slot = active[k];
            ref Run r = ref runs[slot];
            if (clockPaused[r.Clock])
            {
                continue;
            }

            UiTree? t = trees[slot];
            if (t != null && (!t.Alive[r.Element] || t.Generation[r.Element] != r.Generation))
            {
                Release(slot); // the element is gone
                continue;
            }

            r.Elapsed += dt * clockSpeed[r.Clock];
            float time = r.Elapsed - r.Delay;
            if (time < 0)
            {
                continue;
            }

            if (r.Duration <= 0)
            {
                Apply(slot, ref r, End(r));
                Finish(slot);
                continue;
            }

            int loop = (int)(time / r.Duration);
            if (r.Loops > 0 && loop >= r.Loops)
            {
                Apply(slot, ref r, End(r));
                Finish(slot);
                continue;
            }

            float p = time / r.Duration - loop;
            if (r.LoopType == UiLoop.Yoyo && (loop & 1) == 1)
            {
                p = 1 - p;
            }

            Apply(slot, ref r, Value(r, p));
        }

        return activeCount > 0;
    }

    private static Vector2 End(in Run r)
    {
        if (r.Kind != UiMotionKind.Tween)
        {
            return r.From;
        }

        bool back = r.LoopType == UiLoop.Yoyo && r.Loops > 0 && (r.Loops & 1) == 0;
        return back ? r.From : r.To;
    }

    private static Vector2 Value(in Run r, float p)
    {
        switch (r.Kind)
        {
            case UiMotionKind.Punch:
            {
                // ten half-waves, fading out linearly
                float wave = MathF.Sin(p * MathF.PI * 10f) * (1 - p);
                return r.From + r.To * wave;
            }

            case UiMotionKind.Shake:
            {
                // a new random offset thirty times a second, fading out
                uint step = (uint)(p * r.Duration * 30f);
                float fade = 1 - p;
                return r.From + new Vector2(Noise(r.Seed, step, 0) * r.To.X, Noise(r.Seed, step, 1) * r.To.Y) * fade;
            }

            default:
                return Vector2.Lerp(r.From, r.To, Evaluate(r.Ease, p));
        }
    }

    // -1..1, the same for the same seed and step
    private static float Noise(uint seed, uint step, uint axis)
    {
        uint x = seed ^ (step * 0x9E3779B9u) ^ (axis * 0x85EBCA6Bu);
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return (x & 0xFFFFFF) / (float)0x7FFFFF - 1f;
    }

    private static void Apply(int slot, ref Run r, Vector2 v)
    {
        switch (r.Target)
        {
            case Target.Translate:
                trees[slot]!.SetTranslate(r.Element, v.X, v.Y);
                break;
            case Target.Scale:
                trees[slot]!.SetScale(r.Element, v.X, v.Y);
                break;
            case Target.Rotate:
                trees[slot]!.SetRotate(r.Element, v.X);
                break;
            case Target.Opacity:
                trees[slot]!.SetOpacity(r.Element, v.X);
                break;
            case Target.Listener:
                listeners[slot]!.OnMotion(r.Key, v.X, v.Y);
                break;
        }
    }

    private static void Finish(int slot)
    {
        IUiMotionListener? end = ends[slot];
        int key = runs[slot].EndKey;
        Release(slot);
        end?.OnMotionEnd(key);
    }

    private static void Release(int slot)
    {
        ref Run r = ref runs[slot];
        int k = r.Dense;
        int last = active[--activeCount];
        active[k] = last;
        runs[last].Dense = k;
        r.Version++;
        if (r.Version == 0)
        {
            r.Version = 1;
        }

        trees[slot] = null;
        listeners[slot] = null;
        ends[slot] = null;
        free[freeCount++] = slot;
    }

    private static void Grow()
    {
        int n = runs.Length * 2;
        Array.Resize(ref runs, n);
        Array.Resize(ref trees, n);
        Array.Resize(ref listeners, n);
        Array.Resize(ref ends, n);
        Array.Resize(ref active, n);
        Array.Resize(ref free, n);
    }

    // ------------------------------------------------------------------ easing

    /// <summary>The eased progress (0..1 in, about 0..1 out; Back and Elastic overshoot).</summary>
    public static float Evaluate(UiEase ease, float x)
    {
        const float c1 = 1.70158f, c2 = c1 * 1.525f, c3 = c1 + 1, c4 = 2 * MathF.PI / 3;
        switch (ease)
        {
            case UiEase.InQuad: return x * x;
            case UiEase.OutQuad: return 1 - (1 - x) * (1 - x);
            case UiEase.InOutQuad: return x < 0.5f ? 2 * x * x : 1 - (-2 * x + 2) * (-2 * x + 2) / 2;
            case UiEase.InCubic: return x * x * x;
            case UiEase.OutCubic: { float y = 1 - x; return 1 - y * y * y; }
            case UiEase.InOutCubic: return x < 0.5f ? 4 * x * x * x : 1 - MathF.Pow(-2 * x + 2, 3) / 2;
            case UiEase.InSine: return 1 - MathF.Cos(x * MathF.PI / 2);
            case UiEase.OutSine: return MathF.Sin(x * MathF.PI / 2);
            case UiEase.InOutSine: return -(MathF.Cos(MathF.PI * x) - 1) / 2;
            case UiEase.InBack: return c3 * x * x * x - c1 * x * x;
            case UiEase.OutBack: { float y = x - 1; return 1 + c3 * y * y * y + c1 * y * y; }
            case UiEase.InOutBack:
                return x < 0.5f ? MathF.Pow(2 * x, 2) * ((c2 + 1) * 2 * x - c2) / 2
                    : (MathF.Pow(2 * x - 2, 2) * ((c2 + 1) * (x * 2 - 2) + c2) + 2) / 2;
            case UiEase.InBounce: return 1 - BounceOut(1 - x);
            case UiEase.OutBounce: return BounceOut(x);
            case UiEase.InOutBounce: return x < 0.5f ? (1 - BounceOut(1 - 2 * x)) / 2 : (1 + BounceOut(2 * x - 1)) / 2;
            case UiEase.InElastic: return x is 0 or 1 ? x : -MathF.Pow(2, 10 * x - 10) * MathF.Sin((x * 10 - 10.75f) * c4);
            case UiEase.OutElastic: return x is 0 or 1 ? x : MathF.Pow(2, -10 * x) * MathF.Sin((x * 10 - 0.75f) * c4) + 1;
            default: return x;
        }
    }

    private static float BounceOut(float x)
    {
        const float n1 = 7.5625f, d1 = 2.75f;
        if (x < 1 / d1)
        {
            return n1 * x * x;
        }

        if (x < 2 / d1)
        {
            x -= 1.5f / d1;
            return n1 * x * x + 0.75f;
        }

        if (x < 2.5f / d1)
        {
            x -= 2.25f / d1;
            return n1 * x * x + 0.9375f;
        }

        x -= 2.625f / d1;
        return n1 * x * x + 0.984375f;
    }
}
