namespace NexusStudio.AppCore.Ui;

/// <summary>What <see cref="UiTree"/> pins: bits of <see cref="UiTree.Pinned"/>.</summary>
[System.Flags]
public enum UiPin : byte
{
    None = 0,
    Translate = 1,
    Scale = 2,
    Rotate = 4,
    Opacity = 8,
    BackgroundImage = 16,
    All = Translate | Scale | Rotate | Opacity | BackgroundImage,
}

/// <summary>
/// Numeric code style for the properties that animate every frame — UI Toolkit's style.translate, style.scale,
/// style.rotate, style.opacity. A pinned value goes straight into the computed style (no USS text, no restyle, no
/// layout: these never move other elements) and stays over whatever the style sheets say until it is unpinned.
/// Allocation-free; <see cref="UiMotion"/> writes through it.
/// </summary>
public sealed partial class UiTree
{
    internal const int PinStride = 6; // translate x, y; scale x, y; rotate; opacity

    internal int[] PinImage = System.Array.Empty<int>();

    /// <summary>Pinned properties per element (<see cref="UiPin"/> bits).</summary>
    public byte[] Pinned = System.Array.Empty<byte>();
    internal float[] PinValue = System.Array.Empty<float>();

    /// <summary>style.translate in layout units (pixels).</summary>
    public void SetTranslate(int i, float x, float y)
    {
        int b = i * PinStride;
        PinValue[b] = x;
        PinValue[b + 1] = y;
        Pinned[i] |= (byte)UiPin.Translate;
        TranslateX[i] = Length.Px(x);
        TranslateY[i] = Length.Px(y);
        Moved(i);
    }

    /// <summary>style.scale.</summary>
    public void SetScale(int i, float x, float y)
    {
        int b = i * PinStride;
        PinValue[b + 2] = x;
        PinValue[b + 3] = y;
        Pinned[i] |= (byte)UiPin.Scale;
        ScaleX[i] = x;
        ScaleY[i] = y;
        Moved(i);
    }

    /// <summary>style.rotate, degrees.</summary>
    public void SetRotate(int i, float degrees)
    {
        PinValue[i * PinStride + 4] = degrees;
        Pinned[i] |= (byte)UiPin.Rotate;
        Rotate[i] = degrees;
        Moved(i);
    }

    /// <summary>style.opacity.</summary>
    public void SetOpacity(int i, float opacity)
    {
        PinValue[i * PinStride + 5] = opacity;
        Pinned[i] |= (byte)UiPin.Opacity;
        Opacity[i] = opacity;
        Moved(i);
    }

    /// <summary>
    /// style.backgroundImage: a project path (or a name given to <c>AppImages.Add</c>), null for none. Interned once;
    /// setting the same image again costs nothing.
    /// </summary>
    public void SetBackgroundImage(int i, string? path)
    {
        int id = path == null ? 0 : UiNames.Intern(path);
        if ((Pinned[i] & (byte)UiPin.BackgroundImage) != 0 && PinImage[i] == id)
        {
            return;
        }

        PinImage[i] = id;
        Pinned[i] |= (byte)UiPin.BackgroundImage;
        BackgroundImage[i] = id;
        Moved(i);
    }

    /// <summary>Gives the properties back to the style sheets (style.X = StyleKeyword.Null).</summary>
    public void Unpin(int i, UiPin what = UiPin.All)
    {
        if ((Pinned[i] & (byte)what) == 0)
        {
            return;
        }

        Pinned[i] &= (byte)~what;
        MarkStyleDirty(i, false);
    }

    /// <summary>The element is turned in 3D and seen in perspective (<see cref="SetTilt"/>).</summary>
    public bool[] Tilted = System.Array.Empty<bool>();
    /// <summary>Per element: perspective distance, rotation about x, about y (degrees).</summary>
    internal float[] TiltValue = System.Array.Empty<float>();

    /// <summary>
    /// Turns the element with its subtree about its transform-origin — rotate-x, then rotate-y in degrees, CSS's
    /// sense: positive x leans the top away — and shows it in perspective from <paramref name="perspective"/> layout
    /// units in front (CSS perspective(d) rotateX() rotateY(); UI Toolkit has no 3D, so code sets it). Drawn with
    /// perspective-correct texturing; hit testing follows it. Layout does not.
    /// </summary>
    public void SetTilt(int i, float perspective, float rotateX, float rotateY)
    {
        int k = i * 3;
        TiltValue[k] = perspective;
        TiltValue[k + 1] = rotateX;
        TiltValue[k + 2] = rotateY;
        Tilted[i] = rotateX != 0 || rotateY != 0;
        Moved(i);
    }

    public void ClearTilt(int i)
    {
        if (Tilted[i])
        {
            Tilted[i] = false;
            Moved(i);
        }
    }

    internal void ApplyPins(int i, ref ComputedStyle cs)
    {
        int b = i * PinStride;
        byte p = Pinned[i];
        if ((p & (byte)UiPin.Translate) != 0)
        {
            cs.TranslateX = Length.Px(PinValue[b]);
            cs.TranslateY = Length.Px(PinValue[b + 1]);
        }

        if ((p & (byte)UiPin.Scale) != 0)
        {
            cs.ScaleX = PinValue[b + 2];
            cs.ScaleY = PinValue[b + 3];
        }

        if ((p & (byte)UiPin.Rotate) != 0)
        {
            cs.Rotate = PinValue[b + 4];
        }

        if ((p & (byte)UiPin.Opacity) != 0)
        {
            cs.Opacity = PinValue[b + 5];
        }

        if ((p & (byte)UiPin.BackgroundImage) != 0)
        {
            cs.BackgroundImage = PinImage[i];
        }
    }

    private void Moved(int i)
    {
        VisualDirty[i] = true;
        Changed = true;
    }
}
