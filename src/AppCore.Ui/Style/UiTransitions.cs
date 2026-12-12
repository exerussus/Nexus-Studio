using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>A transition started (after its delay), ended or was cancelled. Property is a <see cref="StyleProp"/>.</summary>
public readonly struct UiTransitionStart
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly StyleProp Property;

    public UiTransitionStart(UiTree t, int e, StyleProp p)
    {
        Tree = t.TreeId;
        Element = t.Id(e);
        Property = p;
    }
}

public readonly struct UiTransitionEnd
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly StyleProp Property;

    public UiTransitionEnd(UiTree t, int e, StyleProp p)
    {
        Tree = t.TreeId;
        Element = t.Id(e);
        Property = p;
    }
}

public readonly struct UiTransitionCancel
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly StyleProp Property;

    public UiTransitionCancel(UiTree t, int e, StyleProp p)
    {
        Tree = t.TreeId;
        Element = t.Id(e);
        Property = p;
    }
}

/// <summary>An animatable value: up to four floats and the units of two lengths.</summary>
internal struct TValue
{
    public float X, Y, Z, W;
    public Unit UX, UY;

    public static TValue Len(Length l) => new() { X = l.Value, UX = l.Unit, UY = Unit.Px };

    public static TValue Len2(Length a, Length b) => new() { X = a.Value, UX = a.Unit, Y = b.Value, UY = b.Unit };

    public static TValue Num(float x) => new() { X = x, UX = Unit.Px, UY = Unit.Px };

    public static TValue Num2(float x, float y) => new() { X = x, Y = y, UX = Unit.Px, UY = Unit.Px };

    public static TValue Col(Color4 c) => new() { X = c.R, Y = c.G, Z = c.B, W = c.A, UX = Unit.Px, UY = Unit.Px };

    public Length L => new(X, UX);

    public Length L2 => new(Y, UY);

    public Color4 C => new(X, Y, Z, W);

    public bool Same(in TValue o) => X.Equals(o.X) && Y.Equals(o.Y) && Z.Equals(o.Z) && W.Equals(o.W) && UX == o.UX && UY == o.UY;

    /// <summary>Both values can be interpolated: same units, nothing auto.</summary>
    public bool Compatible(in TValue o) => UX == o.UX && UY == o.UY && UX != Unit.Auto && UY != Unit.Auto;

    public static TValue Lerp(in TValue a, in TValue b, float k) => new()
    {
        X = a.X + (b.X - a.X) * k, Y = a.Y + (b.Y - a.Y) * k, Z = a.Z + (b.Z - a.Z) * k, W = a.W + (b.W - a.W) * k, UX = a.UX, UY = a.UY,
    };
}

/// <summary>One running transition.</summary>
internal struct TransitionRun
{
    public int Element, Generation;
    public StyleProp Property;
    public TValue From, To;
    /// <summary>The start value as CSS defines it for reversing (the end value of the transition this one reversed).</summary>
    public TValue ReversingStart;
    public double Start;
    public float Duration, Delay, ShorteningFactor;
    public byte Easing;
    public bool Started;
}

public sealed partial class UiTree
{
    /// <summary>Time for transitions, seconds; the host sets it before styles are updated.</summary>
    public double Time;

    internal TransitionRun[] Runs = new TransitionRun[16];
    internal int RunCount;
    /// <summary>Running transitions per element (to skip the lookup for most elements).</summary>
    internal byte[] RunsOn = Array.Empty<byte>();
    /// <summary>The element has been styled once: later style changes may transition.</summary>
    internal bool[] Styled = Array.Empty<bool>();
    /// <summary>Inherited animatable properties the element declares itself (bits of <see cref="UiTransitions"/>); the rest follow the parent.</summary>
    internal byte[] OwnText = Array.Empty<byte>();

    /// <summary>Transitions running now.</summary>
    public int RunningTransitions => RunCount;

    private void ResizeTransitions(int capacity)
    {
        Array.Resize(ref RunsOn, capacity);
        Array.Resize(ref Styled, capacity);
        Array.Resize(ref OwnText, capacity);
    }
}

/// <summary>
/// USS transitions: when a restyle changes a property listed in transition-property (or all) on an element that
/// is shown, the value moves from what is on screen to the new one over the duration instead of jumping.
/// The tree holds what is shown, the run table the targets. A target changed mid-way starts from the current
/// value; going back to where a transition came from is shortened by CSS's reversing rule (as UI Toolkit does).
/// Allocation-free once the table has grown.
/// </summary>
public static class UiTransitions
{
    // bits of UiTree.OwnText: inherited properties that animate
    internal const byte OwnColor = 1, OwnFontSize = 2, OwnLetter = 4, OwnWord = 8, OwnParagraph = 16, OwnOutlineColor = 32, OwnOutlineWidth = 64;

    private static readonly StyleProp[] Animatable =
    {
        StyleProp.FlexGrow, StyleProp.FlexShrink, StyleProp.FlexBasis, StyleProp.Width, StyleProp.Height, StyleProp.MinWidth, StyleProp.MinHeight,
        StyleProp.MaxWidth, StyleProp.MaxHeight, StyleProp.MarginLeft, StyleProp.MarginTop, StyleProp.MarginRight, StyleProp.MarginBottom,
        StyleProp.PaddingLeft, StyleProp.PaddingTop, StyleProp.PaddingRight, StyleProp.PaddingBottom, StyleProp.BorderLeftWidth,
        StyleProp.BorderTopWidth, StyleProp.BorderRightWidth, StyleProp.BorderBottomWidth, StyleProp.Left, StyleProp.Top, StyleProp.Right,
        StyleProp.Bottom, StyleProp.BackgroundColor, StyleProp.BorderLeftColor, StyleProp.BorderTopColor, StyleProp.BorderRightColor,
        StyleProp.BorderBottomColor, StyleProp.BorderTopLeftRadius, StyleProp.BorderTopRightRadius, StyleProp.BorderBottomRightRadius,
        StyleProp.BorderBottomLeftRadius, StyleProp.Opacity, StyleProp.UnityBackgroundImageTintColor, StyleProp.Color, StyleProp.FontSize,
        StyleProp.LetterSpacing, StyleProp.WordSpacing, StyleProp.UnityParagraphSpacing, StyleProp.UnityTextOutlineColor,
        StyleProp.UnityTextOutlineWidth, StyleProp.Translate, StyleProp.Scale, StyleProp.Rotate, StyleProp.TransformOrigin,
    };

    // ------------------------------------------------------------------ start (from the cascade)

    /// <summary>
    /// Called by the cascade before the new style is stored: starts, retargets or cancels transitions and puts the
    /// shown value back into <paramref name="cs"/> for properties that animate, so storing does not jump.
    /// </summary>
    internal static void Intercept(UiTree t, int i, ref ComputedStyle cs)
    {
        if (!t.Styled[i])
        {
            return;
        }

        bool any = HasDuration(cs.Transitions);
        if (!any && t.RunsOn[i] == 0)
        {
            return;
        }

        bool shown = t.Display[i] != Display.None && cs.Display != Display.None;
        foreach (StyleProp p in Animatable)
        {
            TValue target = Read(ref cs, p);
            TValue current = Read(t, i, p);
            int run = t.RunsOn[i] > 0 ? Find(t, i, p) : -1;
            TValue oldTarget = run >= 0 ? t.Runs[run].To : current;
            if (target.Same(oldTarget))
            {
                if (run >= 0)
                {
                    Write(ref cs, p, current); // still on its way
                }

                continue;
            }

            if (!any || !shown || !Covers(cs.Transitions, p, out float duration, out float delay, out int easing) || duration + delay <= 0 ||
                duration <= 0 || !current.Compatible(target))
            {
                if (run >= 0)
                {
                    Cancel(t, run);
                }

                continue; // the new value applies at once
            }

            var r = new TransitionRun
            {
                Element = i, Generation = t.Generation[i], Property = p, From = current, To = target, Start = t.Time,
                Duration = duration, Delay = delay, Easing = (byte)easing, ShorteningFactor = 1, ReversingStart = current,
            };
            if (run >= 0)
            {
                ref TransitionRun old = ref t.Runs[run];
                if (target.Same(old.ReversingStart))
                {
                    // going back: shorten by how far the old one got (CSS transitions, reversing rule)
                    float portion = Ease(old.Easing, Progress(old, t.Time));
                    float factor = Math.Clamp(MathF.Abs(portion * old.ShorteningFactor + 1 - old.ShorteningFactor), 0, 1);
                    r.ShorteningFactor = factor;
                    r.Duration = duration * factor;
                    r.Delay = delay < 0 ? delay * factor : delay;
                    r.ReversingStart = old.To;
                }

                old = r;
            }
            else
            {
                Add(t, r);
            }

            Write(ref cs, p, current);
        }
    }

    private static bool HasDuration(in TransitionSet s)
    {
        for (int k = 0; k < s.DurationCount && k < 4; k++)
        {
            if (s.Durations[k] > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Duration, delay and easing for the property: the last matching entry wins; shorter lists repeat.</summary>
    private static bool Covers(in TransitionSet s, StyleProp p, out float duration, out float delay, out int easing)
    {
        duration = delay = 0;
        easing = 0;
        int found = -1;
        for (int k = 0; k < s.PropertyCount && k < 4; k++)
        {
            int id = s.Properties[k];
            if (id == StyleValues.TransitionAll || (id >= 0 && Matches((StyleProp)id, p)))
            {
                found = k;
            }
            else if (id == StyleValues.TransitionNone)
            {
                return false;
            }
        }

        if (found < 0)
        {
            return false;
        }

        duration = s.DurationCount > 0 ? s.Durations[found % Math.Min(4, (int)s.DurationCount)] : 0;
        delay = s.DelayCount > 0 ? s.Delays[found % Math.Min(4, (int)s.DelayCount)] : 0;
        easing = s.EasingCount > 0 ? s.Easings[found % Math.Min(4, (int)s.EasingCount)] : 0;
        return true;
    }

    /// <summary>A transition-property entry (longhand or shorthand) covers a longhand.</summary>
    private static bool Matches(StyleProp entry, StyleProp p) => entry == p || entry switch
    {
        StyleProp.Margin => p is >= StyleProp.MarginLeft and <= StyleProp.MarginBottom,
        StyleProp.Padding => p is >= StyleProp.PaddingLeft and <= StyleProp.PaddingBottom,
        StyleProp.BorderWidth => p is >= StyleProp.BorderLeftWidth and <= StyleProp.BorderBottomWidth,
        StyleProp.BorderColor => p is >= StyleProp.BorderLeftColor and <= StyleProp.BorderBottomColor,
        StyleProp.BorderRadius => p is >= StyleProp.BorderTopLeftRadius and <= StyleProp.BorderBottomLeftRadius,
        StyleProp.Flex => p is StyleProp.FlexGrow or StyleProp.FlexShrink or StyleProp.FlexBasis,
        StyleProp.UnityTextOutline => p is StyleProp.UnityTextOutlineColor or StyleProp.UnityTextOutlineWidth,
        _ => false,
    };

    private static int Find(UiTree t, int e, StyleProp p)
    {
        for (int k = 0; k < t.RunCount; k++)
        {
            if (t.Runs[k].Element == e && t.Runs[k].Property == p)
            {
                return k;
            }
        }

        return -1;
    }

    private static void Add(UiTree t, in TransitionRun r)
    {
        if (t.RunCount == t.Runs.Length)
        {
            Array.Resize(ref t.Runs, t.Runs.Length * 2);
        }

        t.Runs[t.RunCount++] = r;
        t.RunsOn[r.Element]++;
        if (r.Delay <= 0 && Events<UiTransitionStart>.HasReaders)
        {
            Events<UiTransitionStart>.Write(new UiTransitionStart(t, r.Element, r.Property));
        }

        t.Runs[t.RunCount - 1].Started = r.Delay <= 0;
    }

    private static void Remove(UiTree t, int k)
    {
        int e = t.Runs[k].Element;
        if (e < t.RunsOn.Length && t.RunsOn[e] > 0)
        {
            t.RunsOn[e]--;
        }

        t.Runs[k] = t.Runs[--t.RunCount];
    }

    private static void Cancel(UiTree t, int k)
    {
        ref TransitionRun r = ref t.Runs[k];
        if (Events<UiTransitionCancel>.HasReaders)
        {
            Events<UiTransitionCancel>.Write(new UiTransitionCancel(t, r.Element, r.Property));
        }

        Remove(t, k);
    }

    private static float Progress(in TransitionRun r, double now)
    {
        if (r.Duration <= 0)
        {
            return 1;
        }

        return (float)Math.Clamp((now - r.Start - r.Delay) / r.Duration, 0, 1);
    }

    // ------------------------------------------------------------------ step

    /// <summary>Moves running transitions to <see cref="UiTree.Time"/>. Returns true while any runs (keep drawing).</summary>
    public static bool Update(UiTree t)
    {
        double now = t.Time;
        for (int k = t.RunCount - 1; k >= 0; k--)
        {
            ref TransitionRun r = ref t.Runs[k];
            int e = r.Element;
            if (!t.Alive[e] || t.Generation[e] != r.Generation)
            {
                t.Runs[k] = t.Runs[--t.RunCount]; // the element is gone (its counter was reset with it)
                continue;
            }

            if (now < r.Start + r.Delay)
            {
                continue; // waiting: the shown value is the start value
            }

            if (!r.Started)
            {
                r.Started = true;
                if (Events<UiTransitionStart>.HasReaders)
                {
                    Events<UiTransitionStart>.Write(new UiTransitionStart(t, e, r.Property));
                }
            }

            float progress = Progress(r, now);
            if (progress >= 1)
            {
                Write(t, e, r.Property, r.To);
                StyleProp p = r.Property;
                Remove(t, k);
                if (Events<UiTransitionEnd>.HasReaders)
                {
                    Events<UiTransitionEnd>.Write(new UiTransitionEnd(t, e, p));
                }

                continue;
            }

            Write(t, e, r.Property, TValue.Lerp(r.From, r.To, Ease(r.Easing, progress)));
        }

        return t.RunCount > 0;
    }

    // ------------------------------------------------------------------ easing (UI Toolkit's set)

    /// <summary>Eased progress for an easing index (the order of transition-timing-function keywords).</summary>
    public static float Ease(int easing, float x)
    {
        x = Math.Clamp(x, 0, 1);
        const float c1 = 1.70158f, c2 = c1 * 1.525f, c3 = c1 + 1;
        const float c4 = 2 * MathF.PI / 3, c5 = 2 * MathF.PI / 4.5f;
        switch (easing)
        {
            case 0: return Bezier(0.25f, 0.1f, 0.25f, 1f, x); // ease
            case 1: return Bezier(0.42f, 0f, 1f, 1f, x); // ease-in
            case 2: return Bezier(0f, 0f, 0.58f, 1f, x); // ease-out
            case 3: return Bezier(0.42f, 0f, 0.58f, 1f, x); // ease-in-out
            case 4: return x; // linear
            case 5: return 1 - MathF.Cos(x * MathF.PI / 2);
            case 6: return MathF.Sin(x * MathF.PI / 2);
            case 7: return -(MathF.Cos(MathF.PI * x) - 1) / 2;
            case 8: return x * x * x;
            case 9: return 1 - MathF.Pow(1 - x, 3);
            case 10: return x < 0.5f ? 4 * x * x * x : 1 - MathF.Pow(-2 * x + 2, 3) / 2;
            case 11: return 1 - MathF.Sqrt(1 - x * x);
            case 12: return MathF.Sqrt(1 - (x - 1) * (x - 1));
            case 13: return x < 0.5f ? (1 - MathF.Sqrt(1 - 4 * x * x)) / 2 : (MathF.Sqrt(1 - (-2 * x + 2) * (-2 * x + 2)) + 1) / 2;
            case 14: return x is 0 or 1 ? x : -MathF.Pow(2, 10 * x - 10) * MathF.Sin((x * 10 - 10.75f) * c4);
            case 15: return x is 0 or 1 ? x : MathF.Pow(2, -10 * x) * MathF.Sin((x * 10 - 0.75f) * c4) + 1;
            case 16:
                return x is 0 or 1 ? x
                    : x < 0.5f ? -(MathF.Pow(2, 20 * x - 10) * MathF.Sin((20 * x - 11.125f) * c5)) / 2
                    : MathF.Pow(2, -20 * x + 10) * MathF.Sin((20 * x - 11.125f) * c5) / 2 + 1;
            case 17: return c3 * x * x * x - c1 * x * x;
            case 18: return 1 + c3 * MathF.Pow(x - 1, 3) + c1 * MathF.Pow(x - 1, 2);
            case 19:
                return x < 0.5f ? MathF.Pow(2 * x, 2) * ((c2 + 1) * 2 * x - c2) / 2
                    : (MathF.Pow(2 * x - 2, 2) * ((c2 + 1) * (x * 2 - 2) + c2) + 2) / 2;
            case 20: return 1 - BounceOut(1 - x);
            case 21: return BounceOut(x);
            case 22: return x < 0.5f ? (1 - BounceOut(1 - 2 * x)) / 2 : (1 + BounceOut(2 * x - 1)) / 2;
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

    /// <summary>CSS cubic-bezier(x1, y1, x2, y2) at x: Newton steps on the x curve, bisection as a fallback.</summary>
    private static float Bezier(float x1, float y1, float x2, float y2, float x)
    {
        static float Curve(float a, float b, float s) => ((1 - 3 * b + 3 * a) * s + (3 * b - 6 * a)) * s * s + 3 * a * s;

        static float Slope(float a, float b, float s) => 3 * (1 - 3 * b + 3 * a) * s * s + 2 * (3 * b - 6 * a) * s + 3 * a;

        float u = x;
        for (int i = 0; i < 8; i++)
        {
            float err = Curve(x1, x2, u) - x;
            if (MathF.Abs(err) < 1e-5f)
            {
                return Curve(y1, y2, u);
            }

            float d = Slope(x1, x2, u);
            if (MathF.Abs(d) < 1e-6f)
            {
                break;
            }

            u -= err / d;
        }

        float lo = 0, hi = 1;
        u = x;
        for (int i = 0; i < 30; i++)
        {
            float v = Curve(x1, x2, u);
            if (MathF.Abs(v - x) < 1e-5f)
            {
                break;
            }

            if (v < x)
            {
                lo = u;
            }
            else
            {
                hi = u;
            }

            u = (lo + hi) / 2;
        }

        return Curve(y1, y2, u);
    }

    // ------------------------------------------------------------------ values

    private static TValue Read(ref ComputedStyle s, StyleProp p) => p switch
    {
        StyleProp.FlexGrow => TValue.Num(s.Grow),
        StyleProp.FlexShrink => TValue.Num(s.Shrink),
        StyleProp.FlexBasis => TValue.Len(s.Basis),
        StyleProp.Width => TValue.Len(s.Width),
        StyleProp.Height => TValue.Len(s.Height),
        StyleProp.MinWidth => TValue.Len(s.MinWidth),
        StyleProp.MinHeight => TValue.Len(s.MinHeight),
        StyleProp.MaxWidth => TValue.Len(s.MaxWidth),
        StyleProp.MaxHeight => TValue.Len(s.MaxHeight),
        >= StyleProp.MarginLeft and <= StyleProp.MarginBottom => TValue.Len(s.Margin[p - StyleProp.MarginLeft]),
        >= StyleProp.PaddingLeft and <= StyleProp.PaddingBottom => TValue.Len(s.Padding[p - StyleProp.PaddingLeft]),
        >= StyleProp.BorderLeftWidth and <= StyleProp.BorderBottomWidth => TValue.Num(s.Border[p - StyleProp.BorderLeftWidth]),
        >= StyleProp.Left and <= StyleProp.Bottom => TValue.Len(s.Inset[p - StyleProp.Left]),
        StyleProp.BackgroundColor => TValue.Col(s.BackgroundColor),
        >= StyleProp.BorderLeftColor and <= StyleProp.BorderBottomColor => TValue.Col(s.BorderColor[p - StyleProp.BorderLeftColor]),
        >= StyleProp.BorderTopLeftRadius and <= StyleProp.BorderBottomLeftRadius => TValue.Len(s.Radius[p - StyleProp.BorderTopLeftRadius]),
        StyleProp.Opacity => TValue.Num(s.Opacity),
        StyleProp.UnityBackgroundImageTintColor => TValue.Col(s.BackgroundTint),
        StyleProp.Color => TValue.Col(s.Color),
        StyleProp.FontSize => TValue.Num(s.FontSize),
        StyleProp.LetterSpacing => TValue.Num(s.LetterSpacing),
        StyleProp.WordSpacing => TValue.Num(s.WordSpacing),
        StyleProp.UnityParagraphSpacing => TValue.Num(s.ParagraphSpacing),
        StyleProp.UnityTextOutlineColor => TValue.Col(s.OutlineColor),
        StyleProp.UnityTextOutlineWidth => TValue.Num(s.OutlineWidth),
        StyleProp.Translate => TValue.Len2(s.TranslateX, s.TranslateY),
        StyleProp.Scale => TValue.Num2(s.ScaleX, s.ScaleY),
        StyleProp.Rotate => TValue.Num(s.Rotate),
        StyleProp.TransformOrigin => TValue.Len2(s.OriginX, s.OriginY),
        _ => default,
    };

    private static void Write(ref ComputedStyle s, StyleProp p, in TValue v)
    {
        switch (p)
        {
            case StyleProp.FlexGrow: s.Grow = v.X; break;
            case StyleProp.FlexShrink: s.Shrink = v.X; break;
            case StyleProp.FlexBasis: s.Basis = v.L; break;
            case StyleProp.Width: s.Width = v.L; break;
            case StyleProp.Height: s.Height = v.L; break;
            case StyleProp.MinWidth: s.MinWidth = v.L; break;
            case StyleProp.MinHeight: s.MinHeight = v.L; break;
            case StyleProp.MaxWidth: s.MaxWidth = v.L; break;
            case StyleProp.MaxHeight: s.MaxHeight = v.L; break;
            case >= StyleProp.MarginLeft and <= StyleProp.MarginBottom: s.Margin[p - StyleProp.MarginLeft] = v.L; break;
            case >= StyleProp.PaddingLeft and <= StyleProp.PaddingBottom: s.Padding[p - StyleProp.PaddingLeft] = v.L; break;
            case >= StyleProp.BorderLeftWidth and <= StyleProp.BorderBottomWidth: s.Border[p - StyleProp.BorderLeftWidth] = v.X; break;
            case >= StyleProp.Left and <= StyleProp.Bottom: s.Inset[p - StyleProp.Left] = v.L; break;
            case StyleProp.BackgroundColor: s.BackgroundColor = v.C; break;
            case >= StyleProp.BorderLeftColor and <= StyleProp.BorderBottomColor: s.BorderColor[p - StyleProp.BorderLeftColor] = v.C; break;
            case >= StyleProp.BorderTopLeftRadius and <= StyleProp.BorderBottomLeftRadius: s.Radius[p - StyleProp.BorderTopLeftRadius] = v.L; break;
            case StyleProp.Opacity: s.Opacity = v.X; break;
            case StyleProp.UnityBackgroundImageTintColor: s.BackgroundTint = v.C; break;
            case StyleProp.Color: s.Color = v.C; break;
            case StyleProp.FontSize: s.FontSize = v.X; break;
            case StyleProp.LetterSpacing: s.LetterSpacing = v.X; break;
            case StyleProp.WordSpacing: s.WordSpacing = v.X; break;
            case StyleProp.UnityParagraphSpacing: s.ParagraphSpacing = v.X; break;
            case StyleProp.UnityTextOutlineColor: s.OutlineColor = v.C; break;
            case StyleProp.UnityTextOutlineWidth: s.OutlineWidth = v.X; break;
            case StyleProp.Translate:
                s.TranslateX = v.L;
                s.TranslateY = v.L2;
                break;
            case StyleProp.Scale:
                s.ScaleX = v.X;
                s.ScaleY = v.Y;
                break;
            case StyleProp.Rotate: s.Rotate = v.X; break;
            case StyleProp.TransformOrigin:
                s.OriginX = v.L;
                s.OriginY = v.L2;
                break;
        }
    }

    private static TValue Read(UiTree t, int i, StyleProp p) => p switch
    {
        StyleProp.FlexGrow => TValue.Num(t.Grow[i]),
        StyleProp.FlexShrink => TValue.Num(t.Shrink[i]),
        StyleProp.FlexBasis => TValue.Len(t.Basis[i]),
        StyleProp.Width => TValue.Len(t.Width[i]),
        StyleProp.Height => TValue.Len(t.Height[i]),
        StyleProp.MinWidth => TValue.Len(t.MinWidth[i]),
        StyleProp.MinHeight => TValue.Len(t.MinHeight[i]),
        StyleProp.MaxWidth => TValue.Len(t.MaxWidth[i]),
        StyleProp.MaxHeight => TValue.Len(t.MaxHeight[i]),
        >= StyleProp.MarginLeft and <= StyleProp.MarginBottom => TValue.Len(t.Margin[i * 4 + (p - StyleProp.MarginLeft)]),
        >= StyleProp.PaddingLeft and <= StyleProp.PaddingBottom => TValue.Len(t.Padding[i * 4 + (p - StyleProp.PaddingLeft)]),
        >= StyleProp.BorderLeftWidth and <= StyleProp.BorderBottomWidth => TValue.Num(t.Border[i * 4 + (p - StyleProp.BorderLeftWidth)]),
        >= StyleProp.Left and <= StyleProp.Bottom => TValue.Len(t.Inset[i * 4 + (p - StyleProp.Left)]),
        StyleProp.BackgroundColor => TValue.Col(t.BackgroundColor[i]),
        >= StyleProp.BorderLeftColor and <= StyleProp.BorderBottomColor => TValue.Col(t.BorderColor[i * 4 + (p - StyleProp.BorderLeftColor)]),
        >= StyleProp.BorderTopLeftRadius and <= StyleProp.BorderBottomLeftRadius => TValue.Len(t.BorderRadius[i * 4 + (p - StyleProp.BorderTopLeftRadius)]),
        StyleProp.Opacity => TValue.Num(t.Opacity[i]),
        StyleProp.UnityBackgroundImageTintColor => TValue.Col(t.BackgroundTint[i]),
        StyleProp.Color => TValue.Col(t.Color[i]),
        StyleProp.FontSize => TValue.Num(t.FontSize[i]),
        StyleProp.LetterSpacing => TValue.Num(t.LetterSpacing[i]),
        StyleProp.WordSpacing => TValue.Num(t.WordSpacing[i]),
        StyleProp.UnityParagraphSpacing => TValue.Num(t.ParagraphSpacing[i]),
        StyleProp.UnityTextOutlineColor => TValue.Col(t.OutlineColor[i]),
        StyleProp.UnityTextOutlineWidth => TValue.Num(t.OutlineWidth[i]),
        StyleProp.Translate => TValue.Len2(t.TranslateX[i], t.TranslateY[i]),
        StyleProp.Scale => TValue.Num2(t.ScaleX[i], t.ScaleY[i]),
        StyleProp.Rotate => TValue.Num(t.Rotate[i]),
        StyleProp.TransformOrigin => TValue.Len2(t.OriginX[i], t.OriginY[i]),
        _ => default,
    };

    /// <summary>Writes a shown value with the right dirty flags; inherited ones flow on to children that inherit them.</summary>
    private static void Write(UiTree t, int i, StyleProp p, in TValue v)
    {
        t.VisualDirty[i] = true;
        t.Changed = true;
        switch (p)
        {
            case StyleProp.FlexGrow: t.Grow[i] = v.X; break;
            case StyleProp.FlexShrink: t.Shrink[i] = v.X; break;
            case StyleProp.FlexBasis: t.Basis[i] = v.L; break;
            case StyleProp.Width: t.Width[i] = v.L; break;
            case StyleProp.Height: t.Height[i] = v.L; break;
            case StyleProp.MinWidth: t.MinWidth[i] = v.L; break;
            case StyleProp.MinHeight: t.MinHeight[i] = v.L; break;
            case StyleProp.MaxWidth: t.MaxWidth[i] = v.L; break;
            case StyleProp.MaxHeight: t.MaxHeight[i] = v.L; break;
            case >= StyleProp.MarginLeft and <= StyleProp.MarginBottom: t.Margin[i * 4 + (p - StyleProp.MarginLeft)] = v.L; break;
            case >= StyleProp.PaddingLeft and <= StyleProp.PaddingBottom: t.Padding[i * 4 + (p - StyleProp.PaddingLeft)] = v.L; break;
            case >= StyleProp.BorderLeftWidth and <= StyleProp.BorderBottomWidth: t.Border[i * 4 + (p - StyleProp.BorderLeftWidth)] = v.X; break;
            case >= StyleProp.Left and <= StyleProp.Bottom: t.Inset[i * 4 + (p - StyleProp.Left)] = v.L; break;
            case StyleProp.BackgroundColor: t.BackgroundColor[i] = v.C; return;
            case >= StyleProp.BorderLeftColor and <= StyleProp.BorderBottomColor: t.BorderColor[i * 4 + (p - StyleProp.BorderLeftColor)] = v.C; return;
            case >= StyleProp.BorderTopLeftRadius and <= StyleProp.BorderBottomLeftRadius:
                t.BorderRadius[i * 4 + (p - StyleProp.BorderTopLeftRadius)] = v.L;
                return;
            case StyleProp.Opacity: t.Opacity[i] = v.X; return;
            case StyleProp.UnityBackgroundImageTintColor: t.BackgroundTint[i] = v.C; return;
            case StyleProp.Translate:
                t.TranslateX[i] = v.L;
                t.TranslateY[i] = v.L2;
                return;
            case StyleProp.Scale:
                t.ScaleX[i] = v.X;
                t.ScaleY[i] = v.Y;
                return;
            case StyleProp.Rotate: t.Rotate[i] = v.X; return;
            case StyleProp.TransformOrigin:
                t.OriginX[i] = v.L;
                t.OriginY[i] = v.L2;
                return;
            default:
                WriteInherited(t, i, p, v, true);
                return;
        }

        t.MarkDirty(i); // layout properties
    }

    private static void WriteInherited(UiTree t, int i, StyleProp p, in TValue v, bool self)
    {
        byte bit = p switch
        {
            StyleProp.Color => OwnColor,
            StyleProp.FontSize => OwnFontSize,
            StyleProp.LetterSpacing => OwnLetter,
            StyleProp.WordSpacing => OwnWord,
            StyleProp.UnityParagraphSpacing => OwnParagraph,
            StyleProp.UnityTextOutlineColor => OwnOutlineColor,
            _ => OwnOutlineWidth,
        };
        if (!self && (t.OwnText[i] & bit) != 0)
        {
            return; // the child sets its own value
        }

        t.VisualDirty[i] = true;
        switch (p)
        {
            case StyleProp.Color: t.Color[i] = v.C; break;
            case StyleProp.FontSize: t.FontSize[i] = v.X; break;
            case StyleProp.LetterSpacing: t.LetterSpacing[i] = v.X; break;
            case StyleProp.WordSpacing: t.WordSpacing[i] = v.X; break;
            case StyleProp.UnityParagraphSpacing: t.ParagraphSpacing[i] = v.X; break;
            case StyleProp.UnityTextOutlineColor: t.OutlineColor[i] = v.C; break;
            case StyleProp.UnityTextOutlineWidth: t.OutlineWidth[i] = v.X; break;
        }

        if (t.HasMeasure[i] && p is StyleProp.FontSize or StyleProp.LetterSpacing or StyleProp.WordSpacing or StyleProp.UnityParagraphSpacing)
        {
            t.MarkDirty(i);
        }

        for (int c = t.FirstChild[i]; c >= 0; c = t.NextSibling[c])
        {
            WriteInherited(t, c, p, v, false);
        }
    }
}
