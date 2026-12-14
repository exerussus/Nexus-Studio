using System;
using System.Runtime.InteropServices;

namespace NexusStudio.AppCore.Ui;

public static class UiQuadKind
{
    public const float Box = 0;
    public const float Glyph = 1;
    public const float Image = 2;

    /// <summary>
    /// An image's <see cref="UiQuad.Aux"/>: the edges that are not anti-aliased (sums of these), the ones a nine-slice
    /// patch shares with the next patch.
    /// </summary>
    public const float HardLeft = 1, HardTop = 2, HardRight = 4, HardBottom = 8;
}

/// <summary>
/// One drawing primitive, 144 bytes, the same layout as nx_ui_quad in the native core. A rectangle in its
/// own space placed on screen by screen = (M00*x + M01*y + Tx, M10*x + M11*y + Ty) / (Px*x + Py*y + 1).
/// Colours are RGBA8 with red in the lowest byte, straight alpha.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct UiQuad
{
    public float X, Y, W, H;
    public float U0, V0, U1, V1;
    /// <summary>Top-left, top-right, bottom-right, bottom-left (glyphs: [0] is extra weight in pixels).</summary>
    public fixed float Radius[4];
    /// <summary>Left, top, right, bottom.</summary>
    public fixed float Border[4];
    public float M00, M01, M10, M11;
    public float Tx, Ty, Kind, Aux;
    public uint Fill;
    /// <summary>Left, top, right, bottom (glyphs: [0] is the outline colour).</summary>
    public fixed uint BorderColor[4];
    public float RangeX, RangeY;
    public float Soft;
    /// <summary>
    /// Perspective (the projective row of the transform): screen = (M·p + T) / (Px*x + Py*y + 1); 0, 0 = affine.
    /// </summary>
    public float Px, Py;
    private float pad0, pad1;
}

/// <summary>Quads drawn with one texture and one scissor rectangle (framebuffer pixels); same layout as nx_ui_batch.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct UiBatch
{
    public int First, Count;
    public uint Texture;
    /// <summary>ClipW &lt; 0: no clipping.</summary>
    public int ClipX, ClipY, ClipW, ClipH;
    public int Pad;
}

/// <summary>
/// What a frame of UI draws: quads in painter's order and the batches that split them by texture and
/// clip. Boxes do not sample a texture, so they join whatever batch is open. Grows, never shrinks.
/// </summary>
public sealed class UiDrawList
{
    public UiQuad[] Quads = new UiQuad[1024];
    public int QuadCount;
    public UiBatch[] Batches = new UiBatch[64];
    public int BatchCount;

    private uint texture;
    private bool hasTexture;
    private int clipX, clipY, clipW = -1, clipH;

    public void Clear()
    {
        QuadCount = 0;
        BatchCount = 0;
        hasTexture = false;
        clipW = -1;
    }

    /// <summary>Clip for the following quads (framebuffer pixels); w &lt; 0 removes clipping.</summary>
    public void SetClip(int x, int y, int w, int h)
    {
        if (x == clipX && y == clipY && w == clipW && h == clipH)
        {
            return;
        }

        clipX = x;
        clipY = y;
        clipW = w;
        clipH = h;
        if (BatchCount > 0 && Batches[BatchCount - 1].Count > 0)
        {
            OpenBatch();
        }
        else if (BatchCount > 0)
        {
            ref UiBatch b = ref Batches[BatchCount - 1];
            b.ClipX = x;
            b.ClipY = y;
            b.ClipW = w;
            b.ClipH = h;
        }
    }

    /// <summary>Space for one quad that needs <paramref name="tex"/> (or any texture when <paramref name="anyTexture"/>).</summary>
    public ref UiQuad Add(uint tex, bool anyTexture)
    {
        if (BatchCount == 0)
        {
            OpenBatch();
        }

        if (!anyTexture)
        {
            if (!hasTexture)
            {
                Batches[BatchCount - 1].Texture = tex;
                texture = tex;
                hasTexture = true;
            }
            else if (tex != texture)
            {
                OpenBatch();
                Batches[BatchCount - 1].Texture = tex;
                texture = tex;
                hasTexture = true;
            }
        }

        if (QuadCount == Quads.Length)
        {
            Array.Resize(ref Quads, Quads.Length * 2);
        }

        Batches[BatchCount - 1].Count++;
        ref UiQuad q = ref Quads[QuadCount++];
        q = default;
        return ref q;
    }

    private void OpenBatch()
    {
        if (BatchCount == Batches.Length)
        {
            Array.Resize(ref Batches, Batches.Length * 2);
        }

        Batches[BatchCount++] = new UiBatch { First = QuadCount, Texture = 0, ClipX = clipX, ClipY = clipY, ClipW = clipW, ClipH = clipH };
        hasTexture = false;
    }
}
