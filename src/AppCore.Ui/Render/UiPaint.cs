namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Custom drawing of an element (UI Toolkit's generateVisualContent): called while the frame's draw list is built,
/// after the element's own background, image and text and before its children. One object can serve many elements,
/// told apart by key.
/// </summary>
public interface IUiDrawHook
{
    void Draw(int key, ref UiPaint paint);
}

/// <summary>
/// What a draw hook draws with: rectangles and textured rectangles in the element's border box coordinates (layout
/// units), placed with the element's transform (perspective included) and faded with its opacity. Adds to the
/// frame's draw list; allocation-free.
/// </summary>
public ref struct UiPaint
{
    private readonly UiDrawList list;
    private readonly UiAffine m;
    private readonly float opacity;

    /// <summary>The element's border box.</summary>
    public readonly float Width, Height;

    /// <summary>The element being drawn.</summary>
    public readonly int Element;

    internal UiPaint(UiDrawList list, in UiAffine m, float opacity, int element, float width, float height)
    {
        this.list = list;
        this.m = m;
        this.opacity = opacity;
        Element = element;
        Width = width;
        Height = height;
    }

    /// <summary>A filled rectangle (rounded with <paramref name="radius"/>).</summary>
    public unsafe void Rect(float x, float y, float w, float h, Color4 fill, float radius = 0)
    {
        uint color = UiRenderer.Pack(fill, opacity);
        if (w <= 0 || h <= 0 || (color >> 24) == 0)
        {
            return;
        }

        ref UiQuad q = ref list.Add(0, true);
        q.W = w;
        q.H = h;
        q.Kind = UiQuadKind.Box;
        UiRenderer.Place(ref q, m.Translated(x, y));
        for (int k = 0; k < 4; k++)
        {
            q.Radius[k] = radius;
        }

        q.Fill = color;
    }

    /// <summary>
    /// The part (u0, v0)–(u1, v1) of the texture (0..1 over the image) stretched over the rectangle, multiplied by
    /// <paramref name="tint"/>. <paramref name="hardEdges"/> (<see cref="UiQuadKind.HardLeft"/>…) are left without
    /// anti-aliasing: the edges shared with the next tile of a seamless pattern.
    /// </summary>
    public void Image(UiImage image, float x, float y, float w, float h, float u0, float v0, float u1, float v1, Color4 tint, float hardEdges = 0)
    {
        uint color = UiRenderer.Pack(tint, opacity);
        if (w <= 0 || h <= 0 || image.Texture == 0 || (color >> 24) == 0)
        {
            return;
        }

        ref UiQuad q = ref list.Add(image.Texture, false);
        q.Kind = UiQuadKind.Image;
        q.W = w;
        q.H = h;
        q.U0 = u0;
        q.V0 = v0;
        q.U1 = u1;
        q.V1 = v1;
        q.Fill = color;
        q.Aux = hardEdges;
        UiRenderer.Place(ref q, m.Translated(x, y));
    }
}

public sealed partial class UiTree
{
    internal IUiDrawHook?[] DrawHooks = System.Array.Empty<IUiDrawHook?>();
    internal int[] DrawHookKey = System.Array.Empty<int>();

    /// <summary>Draws the element's content with <paramref name="hook"/> as well (null: no custom drawing).</summary>
    public void SetDrawHook(int i, IUiDrawHook? hook, int key = 0)
    {
        DrawHooks[i] = hook;
        DrawHookKey[i] = key;
        VisualDirty[i] = true;
        Changed = true;
    }

    /// <summary>Asks for the element's custom content to be drawn again (it reads state that changed).</summary>
    public void Repaint(int i)
    {
        VisualDirty[i] = true;
        Changed = true;
    }
}
