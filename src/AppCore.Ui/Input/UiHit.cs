using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Picking: which element is under a point, the way it is drawn (offsets, transforms, overflow clipping,
/// display and visibility, picking-mode). Coordinates are layout units of the tree's root space.
/// </summary>
public static class UiHit
{
    /// <summary>Topmost element under (x, y) in the subtree of <paramref name="root"/>, or -1.</summary>
    public static int Pick(UiTree t, int root, float x, float y)
    {
        int p = t.Parent[root];
        if (p >= 0)
        {
            // the subtree sits where its parent is drawn
            ToLocal(t, p, x, y, out x, out y);
        }

        return PickIn(t, root, x, y);
    }

    private static int PickIn(UiTree t, int e, float px, float py)
    {
        if (t.Display[e] == Display.None || t.Hidden[e])
        {
            return -1;
        }

        int p = t.Parent[e];
        float lx = px - (p >= 0 ? t.RectX[e] - t.RectX[p] : t.RectX[e]) - t.OffsetX[e];
        float ly = py - (p >= 0 ? t.RectY[e] - t.RectY[p] : t.RectY[e]) - t.OffsetY[e];
        float w = t.RectW[e], h = t.RectH[e];
        if (UiRenderer.HasTransform(t, e))
        {
            UiAffine inv = UiRenderer.Local(t, e, w, h).Inverse();
            float tx = inv.X(lx, ly), ty = inv.Y(lx, ly);
            lx = tx;
            ly = ty;
        }

        bool inside = lx >= 0 && ly >= 0 && lx < w && ly < h;
        if (!inside && t.Overflow[e] == Overflow.Hidden)
        {
            return -1;
        }

        for (int c = t.LastChild[e]; c >= 0; c = t.PrevSibling[c])
        {
            int hit = PickIn(t, c, lx, ly);
            if (hit >= 0)
            {
                return hit;
            }
        }

        return inside && t.Picking[e] == PickingMode.Position && t.Visibility[e] == Visibility.Visible ? e : -1;
    }

    /// <summary>Transform from the element's border box (layout units) to the root space, as drawn.</summary>
    public static UiAffine ToRoot(UiTree t, int e)
    {
        Span<int> chain = stackalloc int[128];
        int n = 0;
        for (int a = e; a >= 0 && n < chain.Length; a = t.Parent[a])
        {
            chain[n++] = a;
        }

        var m = new UiAffine(1, 0, 0, 1, 0, 0);
        for (int k = n - 1; k >= 0; k--)
        {
            int a = chain[k];
            int p = t.Parent[a];
            m = m.Translated((p >= 0 ? t.RectX[a] - t.RectX[p] : t.RectX[a]) + t.OffsetX[a], (p >= 0 ? t.RectY[a] - t.RectY[p] : t.RectY[a]) + t.OffsetY[a]);
            if (UiRenderer.HasTransform(t, a))
            {
                m = m.Then(UiRenderer.Local(t, a, t.RectW[a], t.RectH[a]));
            }
        }

        return m;
    }

    /// <summary>A root-space point in the element's border box coordinates.</summary>
    public static void ToLocal(UiTree t, int e, float x, float y, out float lx, out float ly)
    {
        UiAffine inv = ToRoot(t, e).Inverse();
        lx = inv.X(x, y);
        ly = inv.Y(x, y);
    }

    /// <summary>True when <paramref name="e"/> is <paramref name="ancestor"/> or lies under it.</summary>
    public static bool IsWithin(UiTree t, int e, int ancestor)
    {
        for (int a = e; a >= 0; a = t.Parent[a])
        {
            if (a == ancestor)
            {
                return true;
            }
        }

        return false;
    }
}
