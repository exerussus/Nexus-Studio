// Flexbox layout: a port of the Yoga layout algorithm (https://github.com/facebook/yoga, v3.2.1,
// algorithm/CalculateLayout.cpp, AbsoluteLayout.cpp, FlexLine.cpp), the engine UI Toolkit uses,
// run with Yoga's classic errata. Yoga is Copyright (c) Meta Platforms, Inc. and affiliates,
// MIT license (see THIRD-PARTY-NOTICES.md).
//
// Differences from Yoga: data lives in the tree tables (no node objects), LTR only, no aspect
// ratio, gap, baseline, auto margins or display: contents (outside the UXML/USS subset); the
// measurement cache matches constraints exactly.
using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Lays out a <see cref="UiTree"/>. Sizes passed between the internal functions follow Yoga's
/// convention: the available size of a child includes its margins. No allocations.
/// </summary>
public static class UiLayout
{
    /// <summary>Lays out the tree under root in a viewport; pixelScale &gt; 0 snaps the drawn rectangles to device pixels.</summary>
    public static void Run(UiTree t, int root, float viewportW, float viewportH, float pixelScale = 1)
    {
        t.LayoutGeneration++;
        snapScale = t.PixelAlignLengths && pixelScale > 0 ? pixelScale : 0;
        float width, height;
        MeasureMode wMode, hMode;
        if (HasDefiniteLength(t, root, true, viewportW))
        {
            width = ResolvedDim(t, root, true, viewportW) + MarginForAxis(t, root, true, viewportW);
            wMode = MeasureMode.Exactly;
        }
        else if (!float.IsNaN(MaxDim(t, root, true, viewportW)))
        {
            width = MaxDim(t, root, true, viewportW);
            wMode = MeasureMode.AtMost;
        }
        else
        {
            width = viewportW;
            wMode = float.IsNaN(width) ? MeasureMode.Undefined : MeasureMode.Exactly;
        }

        if (HasDefiniteLength(t, root, false, viewportH))
        {
            height = ResolvedDim(t, root, false, viewportH) + MarginForAxis(t, root, false, viewportW);
            hMode = MeasureMode.Exactly;
        }
        else if (!float.IsNaN(MaxDim(t, root, false, viewportH)))
        {
            height = MaxDim(t, root, false, viewportH);
            hMode = MeasureMode.AtMost;
        }
        else
        {
            height = viewportH;
            hMode = float.IsNaN(height) ? MeasureMode.Undefined : MeasureMode.Exactly;
        }

        CalculateLayout(t, root, width, height, wMode, hMode, viewportW, viewportH, true);
        t.LayoutX[root] = Margin(t, root, Edge.Left, viewportW) + RelativePosition(t, root, true, viewportW);
        t.LayoutY[root] = Margin(t, root, Edge.Top, viewportW) + RelativePosition(t, root, false, viewportH);
        Absolute(t, root, 0, 0, 0, 0, pixelScale);
    }

    /// <summary>
    /// Absolute rectangles. With a pixel scale they are aligned to device pixels the way Yoga (UI Toolkit's layout engine)
    /// does it: an element's position is its parent's aligned position plus its own offset rounded on its own, and its size
    /// is the distance between its rounded absolute edges, so neighbours never overlap or leave gaps.
    /// </summary>
    private static void Absolute(UiTree t, int i, double parentX, double parentY, float rectX, float rectY, float scale)
    {
        double x = parentX + t.LayoutX[i];
        double y = parentY + t.LayoutY[i];
        t.AbsX[i] = (float)x;
        t.AbsY[i] = (float)y;
        if (scale > 0)
        {
            rectX += Grid(t.LayoutX[i], scale);
            rectY += Grid(t.LayoutY[i], scale);
            t.RectX[i] = rectX;
            t.RectY[i] = rectY;
            t.RectW[i] = Grid(x + t.LayoutW[i], scale) - Grid(x, scale);
            t.RectH[i] = Grid(y + t.LayoutH[i], scale) - Grid(y, scale);
        }
        else
        {
            rectX = (float)x;
            rectY = (float)y;
            t.RectX[i] = rectX;
            t.RectY[i] = rectY;
            t.RectW[i] = t.LayoutW[i];
            t.RectH[i] = t.LayoutH[i];
        }

        for (int c = t.FirstChild[i]; c >= 0; c = t.NextSibling[c])
        {
            if (t.Display[c] != Display.None)
            {
                Absolute(t, c, x, y, rectX, rectY, scale);
            }
        }
    }

    /// <summary>A coordinate rounded to the device pixel grid, half up (with Yoga's tolerance of 0.0001 pixel).</summary>
    private static float Grid(double v, float scale)
    {
        double scaled = v * scale;
        double whole = Math.Floor(scaled);
        double frac = scaled - whole;
        if (frac >= 0.5 - 0.0001)
        {
            whole += 1;
        }

        return (float)(whole / scale);
    }

    // ================================================================== pixel alignment (as UI Toolkit does)

    [ThreadStatic]
    private static float snapScale;

    /// <summary>Device pixels per layout unit of the last <see cref="Run"/> on this thread (0 = no alignment).</summary>
    public static float PixelScale => snapScale;

    /// <summary>A length rounded to whole device pixels (half up), as UI Toolkit resolves pixel lengths.</summary>
    public static float Snap(float v) => snapScale > 0 && !float.IsNaN(v) ? MathF.Floor(v * snapScale + 0.5f) / snapScale : v;

    /// <summary>A measured size rounded up to whole device pixels (text).</summary>
    public static float Ceil(float v) => snapScale > 0 && !float.IsNaN(v) ? MathF.Ceiling(v * snapScale - 0.01f) / snapScale : v;

    /// <summary>Resolves a length; pixel lengths are aligned to device pixels.</summary>
    public static float Resolve(Length l, float reference)
    {
        float v = l.Resolve(reference);
        return l.Unit == Unit.Px ? Snap(v) : v;
    }

    // ================================================================== style helpers

    private static bool IsRow(FlexDirection d) => d == FlexDirection.Row || d == FlexDirection.RowReverse;

    private static bool IsReverse(FlexDirection d) => d == FlexDirection.RowReverse || d == FlexDirection.ColumnReverse;

    private static FlexDirection CrossOf(FlexDirection main) => IsRow(main) ? FlexDirection.Column : FlexDirection.Row;

    private static int FlexStartEdge(FlexDirection d) => d switch
    {
        FlexDirection.Row => Edge.Left,
        FlexDirection.RowReverse => Edge.Right,
        FlexDirection.Column => Edge.Top,
        _ => Edge.Bottom,
    };

    private static int FlexEndEdge(FlexDirection d) => d switch
    {
        FlexDirection.Row => Edge.Right,
        FlexDirection.RowReverse => Edge.Left,
        FlexDirection.Column => Edge.Bottom,
        _ => Edge.Top,
    };

    private static float MaxOrDefined(float a, float b)
    {
        if (!float.IsNaN(a) && !float.IsNaN(b))
        {
            return Math.Max(a, b);
        }

        return float.IsNaN(a) ? b : a;
    }

    private static float MinOrDefined(float a, float b)
    {
        if (!float.IsNaN(a) && !float.IsNaN(b))
        {
            return Math.Min(a, b);
        }

        return float.IsNaN(a) ? b : a;
    }

    private static float Margin(UiTree t, int i, int edge, float ownerWidth)
    {
        float v = Resolve(t.Margin[i * 4 + edge], ownerWidth);
        return float.IsNaN(v) ? 0 : v;
    }

    private static float Padding(UiTree t, int i, int edge, float ownerWidth)
    {
        float v = Resolve(t.Padding[i * 4 + edge], ownerWidth);
        v = float.IsNaN(v) || v < 0 ? 0 : v;
        return t.UseSafeArea[i] ? v + t.SafeArea[edge] : v;
    }

    private static float Border(UiTree t, int i, int edge) => Math.Max(0, Snap(t.Border[i * 4 + edge]));

    private static float PaddingBorder(UiTree t, int i, int edge, float ownerWidth) => Padding(t, i, edge, ownerWidth) + Border(t, i, edge);

    private static float MarginForAxis(UiTree t, int i, bool row, float ownerWidth) =>
        row ? Margin(t, i, Edge.Left, ownerWidth) + Margin(t, i, Edge.Right, ownerWidth)
            : Margin(t, i, Edge.Top, ownerWidth) + Margin(t, i, Edge.Bottom, ownerWidth);

    private static float PaddingAndBorderForAxis(UiTree t, int i, bool row, float ownerWidth) =>
        row ? PaddingBorder(t, i, Edge.Left, ownerWidth) + PaddingBorder(t, i, Edge.Right, ownerWidth)
            : PaddingBorder(t, i, Edge.Top, ownerWidth) + PaddingBorder(t, i, Edge.Bottom, ownerWidth);

    /// <summary>Yoga's processed dimension: when min and max are equal, that value is the size.</summary>
    private static Length Processed(UiTree t, int i, bool width)
    {
        float fixedSize = width ? t.FixedWidth[i] : t.FixedHeight[i];
        if (!float.IsNaN(fixedSize))
        {
            return Length.Px(fixedSize);
        }

        Length max = width ? t.MaxWidth[i] : t.MaxHeight[i];
        Length min = width ? t.MinWidth[i] : t.MinHeight[i];
        if (!max.IsAuto && max.Unit == min.Unit && Math.Abs(max.Value - min.Value) < 0.0001f)
        {
            return max;
        }

        return width ? t.Width[i] : t.Height[i];
    }

    private static bool HasDefiniteLength(UiTree t, int i, bool width, float ownerSize)
    {
        float v = Processed(t, i, width).Resolve(ownerSize);
        return !float.IsNaN(v) && v >= 0;
    }

    private static float ResolvedDim(UiTree t, int i, bool width, float ownerSize) => Processed(t, i, width).Resolve(ownerSize);

    private static float MinDim(UiTree t, int i, bool width, float ownerSize) => (width ? t.MinWidth[i] : t.MinHeight[i]).Resolve(ownerSize);

    private static float MaxDim(UiTree t, int i, bool width, float ownerSize) => (width ? t.MaxWidth[i] : t.MaxHeight[i]).Resolve(ownerSize);

    private static float BoundAxisWithinMinAndMax(UiTree t, int i, bool row, float value, float axisSize)
    {
        float min = MinDim(t, i, row, axisSize);
        float max = MaxDim(t, i, row, axisSize);
        if (max >= 0 && value > max)
        {
            return max;
        }

        if (min >= 0 && value < min)
        {
            return min;
        }

        return value;
    }

    private static float BoundAxis(UiTree t, int i, bool row, float value, float axisSize, float widthSize) =>
        MaxOrDefined(BoundAxisWithinMinAndMax(t, i, row, value, axisSize), PaddingAndBorderForAxis(t, i, row, widthSize));

    private static float ResolveFlexGrow(UiTree t, int i) => t.Parent[i] < 0 ? 0 : t.Grow[i];

    private static float ResolveFlexShrink(UiTree t, int i) => t.Parent[i] < 0 ? 0 : t.Shrink[i];

    private static bool IsFlexible(UiTree t, int i) =>
        t.Position[i] != Position.Absolute && (ResolveFlexGrow(t, i) != 0 || ResolveFlexShrink(t, i) != 0);

    private static Align ChildAlign(UiTree t, int parent, int child) => t.AlignSelf[child] == Align.Auto ? t.AlignItems[parent] : t.AlignSelf[child];

    private static float RelativePosition(UiTree t, int i, bool row, float axisSize)
    {
        Length start = t.Inset[i * 4 + (row ? Edge.Left : Edge.Top)];
        if (!start.IsAuto)
        {
            float v = Resolve(start, axisSize);
            return float.IsNaN(v) ? 0 : v;
        }

        float e = Resolve(t.Inset[i * 4 + (row ? Edge.Right : Edge.Bottom)], axisSize);
        return float.IsNaN(e) ? 0 : -e;
    }

    private static bool InsetDefined(UiTree t, int i, int edge) => !t.Inset[i * 4 + edge].IsAuto;

    private static float InsetValue(UiTree t, int i, int edge, float axisSize)
    {
        float v = Resolve(t.Inset[i * 4 + edge], axisSize);
        return float.IsNaN(v) ? 0 : v;
    }

    private static bool InFlow(UiTree t, int c) => t.Display[c] != Display.None && t.Position[c] != Position.Absolute;

    // ================================================================== cache + dispatch

    private static bool InexactEquals(float a, float b) =>
        (float.IsNaN(a) && float.IsNaN(b)) || (!float.IsNaN(a) && !float.IsNaN(b) && Math.Abs(a - b) < 0.0001f);

    private static bool ExactAndMatches(MeasureMode mode, float size, float last) => mode == MeasureMode.Exactly && InexactEquals(size, last);

    private static bool MaxContentStillFits(MeasureMode mode, float size, MeasureMode lastMode, float last) =>
        mode == MeasureMode.AtMost && lastMode == MeasureMode.Undefined && (size >= last || InexactEquals(size, last));

    private static bool StricterAndValid(MeasureMode mode, float size, MeasureMode lastMode, float lastSize, float last) =>
        lastMode == MeasureMode.AtMost && mode == MeasureMode.AtMost && !float.IsNaN(lastSize) && !float.IsNaN(size) && !float.IsNaN(last) &&
        lastSize > size && (last <= size || InexactEquals(size, last));

    /// <summary>Yoga's canUseCachedMeasurement (used for leaves with a measure function).</summary>
    private static bool CanUseCached(in CacheEntry e, float availW, float availH, MeasureMode wMode, MeasureMode hMode, float marginRow, float marginColumn)
    {
        if ((!float.IsNaN(e.H) && e.H < 0) || (!float.IsNaN(e.W) && e.W < 0))
        {
            return false;
        }

        bool sameW = e.WMode == wMode && InexactEquals(e.AvailW, availW);
        bool sameH = e.HMode == hMode && InexactEquals(e.AvailH, availH);
        bool wOk = sameW || ExactAndMatches(wMode, availW - marginRow, e.W) || MaxContentStillFits(wMode, availW - marginRow, e.WMode, e.W) ||
                   StricterAndValid(wMode, availW - marginRow, e.WMode, e.AvailW, e.W);
        bool hOk = sameH || ExactAndMatches(hMode, availH - marginColumn, e.H) || MaxContentStillFits(hMode, availH - marginColumn, e.HMode, e.H) ||
                   StricterAndValid(hMode, availH - marginColumn, e.HMode, e.AvailH, e.H);
        return wOk && hOk;
    }

    private static bool SameSpec(in CacheEntry e, float availW, float availH, MeasureMode wMode, MeasureMode hMode) =>
        InexactEquals(e.AvailW, availW) && InexactEquals(e.AvailH, availH) && e.WMode == wMode && e.HMode == hMode;

    /// <summary>Yoga's calculateLayoutInternal: the cache in front of the algorithm.</summary>
    private static void CalculateLayout(UiTree t, int i, float availW, float availH, MeasureMode wMode, MeasureMode hMode,
        float ownerW, float ownerH, bool perform)
    {
        ref LayoutCache c = ref t.Cache[i];
        ref NodeLayout n = ref t.Node[i];
        int baseIndex = i * UiTree.MeasurementsPerElement;
        bool needToVisit = t.Dirty[i] && c.Generation != t.LayoutGeneration;
        if (needToVisit)
        {
            c.NextMeasurement = 0;
            c.MeasurementCount = 0;
            c.Layout = new CacheEntry { AvailW = -1, AvailH = -1, W = -1, H = -1 };
        }

        int hit = -2; // -1 = layout entry, >= 0 = measurement slot
        bool leaf = t.HasMeasure[i] && t.Measure != null && t.FirstChild[i] < 0;
        if (leaf)
        {
            float marginRow = MarginForAxis(t, i, true, ownerW), marginColumn = MarginForAxis(t, i, false, ownerW);
            if (CanUseCached(c.Layout, availW, availH, wMode, hMode, marginRow, marginColumn))
            {
                hit = -1;
            }
            else
            {
                for (int k = 0; k < c.MeasurementCount; k++)
                {
                    if (CanUseCached(t.Measurements[baseIndex + k], availW, availH, wMode, hMode, marginRow, marginColumn))
                    {
                        hit = k;
                        break;
                    }
                }
            }
        }
        else if (perform)
        {
            if (SameSpec(c.Layout, availW, availH, wMode, hMode))
            {
                hit = -1;
            }
        }
        else
        {
            for (int k = 0; k < c.MeasurementCount; k++)
            {
                if (SameSpec(t.Measurements[baseIndex + k], availW, availH, wMode, hMode))
                {
                    hit = k;
                    break;
                }
            }
        }

        if (!needToVisit && hit != -2)
        {
            ref CacheEntry e = ref hit == -1 ? ref c.Layout : ref t.Measurements[baseIndex + hit];
            n.MeasuredW = e.W;
            n.MeasuredH = e.H;
        }
        else
        {
            Impl(t, i, availW, availH, wMode, hMode, ownerW, ownerH, perform);
            if (hit == -2)
            {
                var entry = new CacheEntry { AvailW = availW, AvailH = availH, WMode = wMode, HMode = hMode, W = n.MeasuredW, H = n.MeasuredH };
                if (perform)
                {
                    c.Layout = entry;
                }
                else
                {
                    if (c.NextMeasurement == UiTree.MeasurementsPerElement)
                    {
                        c.NextMeasurement = 0;
                    }

                    t.Measurements[baseIndex + c.NextMeasurement] = entry;
                    c.NextMeasurement++;
                    c.MeasurementCount = c.NextMeasurement;
                }
            }
        }

        if (perform)
        {
            t.LayoutW[i] = n.MeasuredW;
            t.LayoutH[i] = n.MeasuredH;
            t.Dirty[i] = false;
        }

        c.Generation = t.LayoutGeneration;
    }

    /// <summary>
    /// A hidden subtree: no layout, and no cache either (Yoga resets the whole layout record): when shown again it
    /// is laid out like a new element instead of taking cached sizes of boxes that were zeroed here.
    /// </summary>
    private static void ZeroOut(UiTree t, int i)
    {
        t.LayoutX[i] = t.LayoutY[i] = t.LayoutW[i] = t.LayoutH[i] = 0;
        t.Node[i] = default;
        t.Node[i].ComputedBasis = float.NaN;
        t.Cache[i] = default;
        t.Cache[i].Layout = new CacheEntry { AvailW = -1, AvailH = -1, W = -1, H = -1 };
        t.Dirty[i] = true;
        for (int c = t.FirstChild[i]; c >= 0; c = t.NextSibling[c])
        {
            ZeroOut(t, c);
        }
    }

    // ================================================================== leaves

    private static void MeasureWithFunc(UiTree t, int i, float availW, float availH, MeasureMode wMode, MeasureMode hMode, float ownerW, float ownerH)
    {
        if (wMode == MeasureMode.Undefined)
        {
            availW = float.NaN;
        }

        if (hMode == MeasureMode.Undefined)
        {
            availH = float.NaN;
        }

        float pbRow = PaddingAndBorderForAxis(t, i, true, ownerW);
        float pbCol = PaddingAndBorderForAxis(t, i, false, ownerW);
        ref NodeLayout n = ref t.Node[i];
        if (wMode == MeasureMode.Exactly && hMode == MeasureMode.Exactly)
        {
            n.MeasuredW = BoundAxis(t, i, true, availW, ownerW, ownerW);
            n.MeasuredH = BoundAxis(t, i, false, availH, ownerH, ownerW);
            return;
        }

        float innerW = float.IsNaN(availW) ? availW : Math.Max(0, availW - pbRow);
        float innerH = float.IsNaN(availH) ? availH : Math.Max(0, availH - pbCol);
        t.Measure!(t, i, innerW, wMode, innerH, hMode, out float mw, out float mh);
        n.MeasuredW = BoundAxis(t, i, true, wMode == MeasureMode.Exactly ? availW : mw + pbRow, ownerW, ownerW);
        n.MeasuredH = BoundAxis(t, i, false, hMode == MeasureMode.Exactly ? availH : mh + pbCol, ownerH, ownerW);
    }

    private static void MeasureWithoutChildren(UiTree t, int i, float availW, float availH, MeasureMode wMode, MeasureMode hMode, float ownerW, float ownerH)
    {
        float w = wMode == MeasureMode.Exactly ? availW : PaddingAndBorderForAxis(t, i, true, ownerW);
        float h = hMode == MeasureMode.Exactly ? availH : PaddingAndBorderForAxis(t, i, false, ownerW);
        t.Node[i].MeasuredW = BoundAxis(t, i, true, w, ownerW, ownerW);
        t.Node[i].MeasuredH = BoundAxis(t, i, false, h, ownerH, ownerW);
    }

    private static bool MeasureFixed(UiTree t, int i, float availW, float availH, MeasureMode wMode, MeasureMode hMode, float ownerW, float ownerH)
    {
        if ((!float.IsNaN(availW) && wMode == MeasureMode.AtMost && availW <= 0) ||
            (!float.IsNaN(availH) && hMode == MeasureMode.AtMost && availH <= 0) ||
            (wMode == MeasureMode.Exactly && hMode == MeasureMode.Exactly))
        {
            t.Node[i].MeasuredW = BoundAxis(t, i, true, float.IsNaN(availW) || (wMode == MeasureMode.AtMost && availW < 0) ? 0 : availW, ownerW, ownerW);
            t.Node[i].MeasuredH = BoundAxis(t, i, false, float.IsNaN(availH) || (hMode == MeasureMode.AtMost && availH < 0) ? 0 : availH, ownerH, ownerW);
            return true;
        }

        return false;
    }

    private static float AvailableInner(UiTree t, int i, bool width, float availDim, float pb, float ownerDim)
    {
        float inner = availDim - pb;
        if (!float.IsNaN(inner))
        {
            float min = MinDim(t, i, width, ownerDim);
            float max = MaxDim(t, i, width, ownerDim);
            float minInner = float.IsNaN(min) ? 0 : min - pb;
            float maxInner = float.IsNaN(max) ? float.MaxValue : max - pb;
            inner = MaxOrDefined(MinOrDefined(inner, maxInner), minInner);
        }

        return inner;
    }

    private static void ConstrainMaxSizeForMode(UiTree t, int i, bool row, float ownerAxisSize, float ownerWidth, ref MeasureMode mode, ref float size)
    {
        float max = MaxDim(t, i, row, ownerAxisSize);
        if (!float.IsNaN(max))
        {
            max += MarginForAxis(t, i, row, ownerWidth);
        }

        switch (mode)
        {
            case MeasureMode.Exactly:
            case MeasureMode.AtMost:
                if (!float.IsNaN(max) && !(size < max))
                {
                    size = max;
                }

                break;
            default:
                if (!float.IsNaN(max))
                {
                    mode = MeasureMode.AtMost;
                    size = max;
                }

                break;
        }
    }

    // ================================================================== flex basis

    private static void ComputeFlexBasisForChild(UiTree t, int node, int child, float width, MeasureMode widthMode, float height,
        float ownerW, float ownerH, MeasureMode heightMode)
    {
        FlexDirection mainAxis = t.Direction[node];
        bool isMainAxisRow = IsRow(mainAxis);
        float mainAxisSize = isMainAxisRow ? width : height;
        float mainAxisOwnerSize = isMainAxisRow ? ownerW : ownerH;
        float resolvedBasis = t.Basis[child].Resolve(mainAxisOwnerSize);
        bool isRowDimDefined = HasDefiniteLength(t, child, true, ownerW);
        bool isColDimDefined = HasDefiniteLength(t, child, false, ownerH);
        ref NodeLayout cl = ref t.Node[child];

        if (!float.IsNaN(resolvedBasis) && !float.IsNaN(mainAxisSize))
        {
            if (float.IsNaN(cl.ComputedBasis))
            {
                cl.ComputedBasis = MaxOrDefined(resolvedBasis, PaddingAndBorderForAxis(t, child, isMainAxisRow, ownerW));
            }
        }
        else if (isMainAxisRow && isRowDimDefined)
        {
            cl.ComputedBasis = MaxOrDefined(ResolvedDim(t, child, true, ownerW), PaddingAndBorderForAxis(t, child, true, ownerW));
        }
        else if (!isMainAxisRow && isColDimDefined)
        {
            cl.ComputedBasis = MaxOrDefined(ResolvedDim(t, child, false, ownerH), PaddingAndBorderForAxis(t, child, false, ownerW));
        }
        else
        {
            float childWidth = float.NaN, childHeight = float.NaN;
            MeasureMode childWidthMode = MeasureMode.Undefined, childHeightMode = MeasureMode.Undefined;
            float marginRow = MarginForAxis(t, child, true, ownerW);
            float marginColumn = MarginForAxis(t, child, false, ownerW);
            if (isRowDimDefined)
            {
                childWidth = ResolvedDim(t, child, true, ownerW) + marginRow;
                childWidthMode = MeasureMode.Exactly;
            }

            if (isColDimDefined)
            {
                childHeight = ResolvedDim(t, child, false, ownerH) + marginColumn;
                childHeightMode = MeasureMode.Exactly;
            }

            if (float.IsNaN(childWidth) && !float.IsNaN(width))
            {
                childWidth = width;
                childWidthMode = MeasureMode.AtMost;
            }

            if (float.IsNaN(childHeight) && !float.IsNaN(height))
            {
                childHeight = height;
                childHeightMode = MeasureMode.AtMost;
            }

            bool hasExactWidth = !float.IsNaN(width) && widthMode == MeasureMode.Exactly;
            bool childWidthStretch = ChildAlign(t, node, child) == Align.Stretch && childWidthMode != MeasureMode.Exactly;
            if (!isMainAxisRow && !isRowDimDefined && hasExactWidth && childWidthStretch)
            {
                childWidth = width;
                childWidthMode = MeasureMode.Exactly;
            }

            bool hasExactHeight = !float.IsNaN(height) && heightMode == MeasureMode.Exactly;
            bool childHeightStretch = ChildAlign(t, node, child) == Align.Stretch && childHeightMode != MeasureMode.Exactly;
            if (isMainAxisRow && !isColDimDefined && hasExactHeight && childHeightStretch)
            {
                childHeight = height;
                childHeightMode = MeasureMode.Exactly;
            }

            ConstrainMaxSizeForMode(t, child, true, ownerW, ownerW, ref childWidthMode, ref childWidth);
            ConstrainMaxSizeForMode(t, child, false, ownerH, ownerW, ref childHeightMode, ref childHeight);
            CalculateLayout(t, child, childWidth, childHeight, childWidthMode, childHeightMode, ownerW, ownerH, false);
            cl.ComputedBasis = MaxOrDefined(isMainAxisRow ? cl.MeasuredW : cl.MeasuredH, PaddingAndBorderForAxis(t, child, isMainAxisRow, ownerW));
        }
    }

    private static float ComputeFlexBasisForChildren(UiTree t, int node, float availableInnerWidth, float availableInnerHeight,
        MeasureMode widthMode, MeasureMode heightMode, FlexDirection mainAxis, bool perform)
    {
        float totalOuterFlexBasis = 0;
        int singleFlexChild = -1;
        MeasureMode modeMain = IsRow(mainAxis) ? widthMode : heightMode;
        if (modeMain == MeasureMode.Exactly)
        {
            for (int c = t.FirstChild[node]; c >= 0; c = t.NextSibling[c])
            {
                if (IsFlexible(t, c))
                {
                    if (singleFlexChild >= 0 || Math.Abs(ResolveFlexGrow(t, c)) < 0.0001f || Math.Abs(ResolveFlexShrink(t, c)) < 0.0001f)
                    {
                        singleFlexChild = -1;
                        break;
                    }

                    singleFlexChild = c;
                }
            }
        }

        FlexDirection crossAxis = CrossOf(mainAxis);
        for (int c = t.FirstChild[node]; c >= 0; c = t.NextSibling[c])
        {
            if (t.Display[c] == Display.None)
            {
                ZeroOut(t, c);
                continue;
            }

            if (perform)
            {
                // margin plus relative offset from the flex-start edges
                ref NodeLayout cl = ref t.Node[c];
                bool mainRow = IsRow(mainAxis);
                cl.PosMain = Margin(t, c, FlexStartEdge(mainAxis), availableInnerWidth) +
                             RelativeOnEdge(t, c, mainAxis, mainRow ? availableInnerWidth : availableInnerHeight);
                cl.PosCross = Margin(t, c, FlexStartEdge(crossAxis), availableInnerWidth) +
                              RelativeOnEdge(t, c, crossAxis, mainRow ? availableInnerHeight : availableInnerWidth);
            }

            if (t.Position[c] == Position.Absolute)
            {
                continue;
            }

            if (c == singleFlexChild)
            {
                t.Node[c].ComputedBasis = 0;
            }
            else
            {
                ComputeFlexBasisForChild(t, node, c, availableInnerWidth, widthMode, availableInnerHeight, availableInnerWidth, availableInnerHeight, heightMode);
            }

            totalOuterFlexBasis += t.Node[c].ComputedBasis + MarginForAxis(t, c, IsRow(mainAxis), availableInnerWidth);
        }

        return totalOuterFlexBasis;
    }

    /// <summary>Relative offset as Yoga stores it on the flex-start edge of an axis.</summary>
    private static float RelativeOnEdge(UiTree t, int c, FlexDirection axis, float axisSize)
    {
        if (t.Position[c] == Position.Absolute)
        {
            return RelativePosition(t, c, IsRow(axis), axisSize);
        }

        return RelativePosition(t, c, IsRow(axis), axisSize);
    }

    // ================================================================== flexible lengths

    private struct Line
    {
        public int First;      // first child of the line (any kind)
        public int End;        // child after the line, -1 at the end
        public int Items;
        public float SizeConsumed;
        public float TotalGrow;
        public float TotalShrinkScaled;
        public float RemainingFreeSpace;
        public float MainDim;
        public float CrossDim;
    }

    private static Line CalculateFlexLine(UiTree t, int node, int start, float ownerWidth, float mainAxisOwnerSize, float availableInnerWidth,
        float availableInnerMainDim, int lineIndex)
    {
        var line = new Line { First = start, End = -1 };
        FlexDirection mainAxis = t.Direction[node];
        bool row = IsRow(mainAxis);
        bool wrap = t.Wrap[node] != Wrap.NoWrap;
        float consumedIncludingMin = 0;
        int c = start;
        for (; c >= 0; c = t.NextSibling[c])
        {
            if (!InFlow(t, c))
            {
                continue;
            }

            t.Node[c].Line = lineIndex;
            float marginMain = MarginForAxis(t, c, row, availableInnerWidth);
            float basisMinMax = BoundAxisWithinMinAndMax(t, c, row, t.Node[c].ComputedBasis, mainAxisOwnerSize);
            if (consumedIncludingMin + basisMinMax + marginMain > availableInnerMainDim && wrap && line.Items > 0)
            {
                break;
            }

            consumedIncludingMin += basisMinMax + marginMain;
            line.SizeConsumed += basisMinMax + marginMain;
            if (IsFlexible(t, c))
            {
                line.TotalGrow += ResolveFlexGrow(t, c);
                line.TotalShrinkScaled += -ResolveFlexShrink(t, c) * t.Node[c].ComputedBasis;
            }

            line.Items++;
        }

        line.End = c;
        if (line.TotalGrow > 0 && line.TotalGrow < 1)
        {
            line.TotalGrow = 1;
        }

        if (line.TotalShrinkScaled > 0 && line.TotalShrinkScaled < 1)
        {
            line.TotalShrinkScaled = 1;
        }

        return line;
    }

    private static void DistributeFirstPass(UiTree t, ref Line line, FlexDirection mainAxis, float mainAxisOwnerSize, float availableInnerMainDim, float availableInnerWidth)
    {
        bool row = IsRow(mainAxis);
        float delta = 0;
        for (int c = line.First; c != line.End; c = t.NextSibling[c])
        {
            if (!InFlow(t, c))
            {
                continue;
            }

            float childFlexBasis = BoundAxisWithinMinAndMax(t, c, row, t.Node[c].ComputedBasis, mainAxisOwnerSize);
            if (line.RemainingFreeSpace < 0)
            {
                float factor = -ResolveFlexShrink(t, c) * childFlexBasis;
                if (!float.IsNaN(factor) && factor != 0)
                {
                    float baseSize = childFlexBasis + line.RemainingFreeSpace / line.TotalShrinkScaled * factor;
                    float bound = BoundAxis(t, c, row, baseSize, availableInnerMainDim, availableInnerWidth);
                    if (!float.IsNaN(baseSize) && !float.IsNaN(bound) && baseSize != bound)
                    {
                        delta += bound - childFlexBasis;
                        line.TotalShrinkScaled -= -ResolveFlexShrink(t, c) * t.Node[c].ComputedBasis;
                    }
                }
            }
            else if (!float.IsNaN(line.RemainingFreeSpace) && line.RemainingFreeSpace > 0)
            {
                float grow = ResolveFlexGrow(t, c);
                if (!float.IsNaN(grow) && grow != 0)
                {
                    float baseSize = childFlexBasis + line.RemainingFreeSpace / line.TotalGrow * grow;
                    float bound = BoundAxis(t, c, row, baseSize, availableInnerMainDim, availableInnerWidth);
                    if (!float.IsNaN(baseSize) && !float.IsNaN(bound) && baseSize != bound)
                    {
                        delta += bound - childFlexBasis;
                        line.TotalGrow -= grow;
                    }
                }
            }
        }

        line.RemainingFreeSpace -= delta;
    }

    private static float DistributeSecondPass(UiTree t, int node, ref Line line, FlexDirection mainAxis, float mainAxisOwnerSize,
        float availableInnerMainDim, float availableInnerCrossDim, float availableInnerWidth, float availableInnerHeight,
        bool mainAxisOverflows, MeasureMode modeCross, bool perform)
    {
        bool row = IsRow(mainAxis);
        bool wrap = t.Wrap[node] != Wrap.NoWrap;
        float delta = 0;
        for (int c = line.First; c != line.End; c = t.NextSibling[c])
        {
            if (!InFlow(t, c))
            {
                continue;
            }

            float childFlexBasis = BoundAxisWithinMinAndMax(t, c, row, t.Node[c].ComputedBasis, mainAxisOwnerSize);
            float updatedMainSize = childFlexBasis;
            if (!float.IsNaN(line.RemainingFreeSpace) && line.RemainingFreeSpace < 0)
            {
                float factor = -ResolveFlexShrink(t, c) * childFlexBasis;
                if (factor != 0)
                {
                    float childSize = !float.IsNaN(line.TotalShrinkScaled) && line.TotalShrinkScaled == 0
                        ? childFlexBasis + factor
                        : childFlexBasis + line.RemainingFreeSpace / line.TotalShrinkScaled * factor;
                    updatedMainSize = BoundAxis(t, c, row, childSize, availableInnerMainDim, availableInnerWidth);
                }
            }
            else if (!float.IsNaN(line.RemainingFreeSpace) && line.RemainingFreeSpace > 0)
            {
                float grow = ResolveFlexGrow(t, c);
                if (!float.IsNaN(grow) && grow != 0)
                {
                    updatedMainSize = BoundAxis(t, c, row, childFlexBasis + line.RemainingFreeSpace / line.TotalGrow * grow,
                        availableInnerMainDim, availableInnerWidth);
                }
            }

            delta += updatedMainSize - childFlexBasis;
            float marginMain = MarginForAxis(t, c, row, availableInnerWidth);
            float marginCross = MarginForAxis(t, c, !row, availableInnerWidth);
            float childCrossSize;
            float childMainSize = updatedMainSize + marginMain;
            MeasureMode childCrossMode;
            MeasureMode childMainMode = MeasureMode.Exactly;
            bool crossDefinite = HasDefiniteLength(t, c, !row, availableInnerCrossDim);
            if (!float.IsNaN(availableInnerCrossDim) && !crossDefinite && modeCross == MeasureMode.Exactly &&
                !(wrap && mainAxisOverflows) && ChildAlign(t, node, c) == Align.Stretch)
            {
                childCrossSize = availableInnerCrossDim;
                childCrossMode = MeasureMode.Exactly;
            }
            else if (!crossDefinite)
            {
                childCrossSize = availableInnerCrossDim;
                childCrossMode = float.IsNaN(childCrossSize) ? MeasureMode.Undefined : MeasureMode.AtMost;
            }
            else
            {
                childCrossSize = ResolvedDim(t, c, !row, availableInnerCrossDim) + marginCross;
                bool loosePercent = Processed(t, c, !row).Unit == Unit.Percent && modeCross != MeasureMode.Exactly;
                childCrossMode = float.IsNaN(childCrossSize) || loosePercent ? MeasureMode.Undefined : MeasureMode.Exactly;
            }

            ConstrainMaxSizeForMode(t, c, row, availableInnerMainDim, availableInnerWidth, ref childMainMode, ref childMainSize);
            ConstrainMaxSizeForMode(t, c, !row, availableInnerCrossDim, availableInnerWidth, ref childCrossMode, ref childCrossSize);
            bool requiresStretchLayout = !crossDefinite && ChildAlign(t, node, c) == Align.Stretch;
            float childWidth = row ? childMainSize : childCrossSize;
            float childHeight = row ? childCrossSize : childMainSize;
            MeasureMode childWidthMode = row ? childMainMode : childCrossMode;
            MeasureMode childHeightMode = row ? childCrossMode : childMainMode;
            CalculateLayout(t, c, childWidth, childHeight, childWidthMode, childHeightMode, availableInnerWidth, availableInnerHeight,
                perform && !requiresStretchLayout);
        }

        return delta;
    }

    private static void ResolveFlexibleLength(UiTree t, int node, ref Line line, FlexDirection mainAxis, float mainAxisOwnerSize,
        float availableInnerMainDim, float availableInnerCrossDim, float availableInnerWidth, float availableInnerHeight,
        bool mainAxisOverflows, MeasureMode modeCross, bool perform)
    {
        float original = line.RemainingFreeSpace;
        DistributeFirstPass(t, ref line, mainAxis, mainAxisOwnerSize, availableInnerMainDim, availableInnerWidth);
        float distributed = DistributeSecondPass(t, node, ref line, mainAxis, mainAxisOwnerSize, availableInnerMainDim, availableInnerCrossDim,
            availableInnerWidth, availableInnerHeight, mainAxisOverflows, modeCross, perform);
        line.RemainingFreeSpace = original - distributed;
    }

    private static void JustifyMainAxis(UiTree t, int node, ref Line line, FlexDirection mainAxis, MeasureMode modeMain, MeasureMode modeCross,
        float mainAxisOwnerSize, float ownerWidth, float availableInnerMainDim, float availableInnerCrossDim, float availableInnerWidth, bool perform)
    {
        bool row = IsRow(mainAxis);
        float leadingPb = PaddingBorder(t, node, FlexStartEdge(mainAxis), ownerWidth);
        float trailingPb = PaddingBorder(t, node, FlexEndEdge(mainAxis), ownerWidth);
        if (modeMain == MeasureMode.AtMost && line.RemainingFreeSpace > 0)
        {
            float min = MinDim(t, node, row, mainAxisOwnerSize);
            if (!float.IsNaN(min))
            {
                float minAvailableMainDim = min - leadingPb - trailingPb;
                float occupied = availableInnerMainDim - line.RemainingFreeSpace;
                line.RemainingFreeSpace = MaxOrDefined(0, minAvailableMainDim - occupied);
            }
            else
            {
                line.RemainingFreeSpace = 0;
            }
        }

        float leadingMainDim = 0, betweenMainDim = 0;
        Justify justify = t.Justify[node];
        if (line.RemainingFreeSpace < 0)
        {
            // fallback alignment for negative free space
            justify = justify switch
            {
                Justify.SpaceBetween => Justify.FlexStart,
                Justify.SpaceAround => Justify.FlexStart,
                Justify.SpaceEvenly => Justify.FlexStart,
                _ => justify,
            };
        }

        int n = line.Items;
        switch (justify)
        {
            case Justify.Center: leadingMainDim = line.RemainingFreeSpace / 2; break;
            case Justify.FlexEnd: leadingMainDim = line.RemainingFreeSpace; break;
            case Justify.SpaceBetween:
                if (n > 1)
                {
                    betweenMainDim += line.RemainingFreeSpace / (n - 1);
                }

                break;
            case Justify.SpaceEvenly:
                leadingMainDim = line.RemainingFreeSpace / (n + 1);
                betweenMainDim += leadingMainDim;
                break;
            case Justify.SpaceAround:
                leadingMainDim = 0.5f * line.RemainingFreeSpace / n;
                betweenMainDim += leadingMainDim * 2;
                break;
        }

        line.MainDim = leadingPb + leadingMainDim;
        line.CrossDim = 0;
        bool canSkipFlex = !perform && modeCross == MeasureMode.Exactly;
        int k = 0;
        for (int c = line.First; c != line.End; c = t.NextSibling[c])
        {
            if (!InFlow(t, c))
            {
                continue;
            }

            k++;
            ref NodeLayout cl = ref t.Node[c];
            if (perform)
            {
                cl.PosMain += line.MainDim;
            }

            if (k < n)
            {
                line.MainDim += betweenMainDim;
            }

            if (canSkipFlex)
            {
                line.MainDim += MarginForAxis(t, c, row, availableInnerWidth) + cl.ComputedBasis;
                line.CrossDim = availableInnerCrossDim;
            }
            else
            {
                line.MainDim += (row ? cl.MeasuredW : cl.MeasuredH) + MarginForAxis(t, c, row, availableInnerWidth);
                line.CrossDim = MaxOrDefined(line.CrossDim, (row ? cl.MeasuredH : cl.MeasuredW) + MarginForAxis(t, c, !row, availableInnerWidth));
            }
        }

        line.MainDim += trailingPb;
    }

    // ================================================================== the main algorithm

    private static void Impl(UiTree t, int node, float availableWidth, float availableHeight, MeasureMode widthMode, MeasureMode heightMode,
        float ownerWidth, float ownerHeight, bool perform)
    {
        float marginAxisRow = MarginForAxis(t, node, true, ownerWidth);
        float marginAxisColumn = MarginForAxis(t, node, false, ownerWidth);

        if (t.HasMeasure[node] && t.Measure != null && t.FirstChild[node] < 0)
        {
            MeasureWithFunc(t, node, availableWidth - marginAxisRow, availableHeight - marginAxisColumn, widthMode, heightMode, ownerWidth, ownerHeight);
            return;
        }

        if (t.FirstChild[node] < 0)
        {
            MeasureWithoutChildren(t, node, availableWidth - marginAxisRow, availableHeight - marginAxisColumn, widthMode, heightMode, ownerWidth, ownerHeight);
            return;
        }

        if (!perform && MeasureFixed(t, node, availableWidth - marginAxisRow, availableHeight - marginAxisColumn, widthMode, heightMode, ownerWidth, ownerHeight))
        {
            return;
        }

        FlexDirection mainAxis = t.Direction[node];
        FlexDirection crossAxis = CrossOf(mainAxis);
        bool isMainAxisRow = IsRow(mainAxis);
        bool isNodeFlexWrap = t.Wrap[node] != Wrap.NoWrap;
        float mainAxisOwnerSize = isMainAxisRow ? ownerWidth : ownerHeight;
        float crossAxisOwnerSize = isMainAxisRow ? ownerHeight : ownerWidth;
        float pbMain = PaddingAndBorderForAxis(t, node, isMainAxisRow, ownerWidth);
        float pbCross = PaddingAndBorderForAxis(t, node, !isMainAxisRow, ownerWidth);
        float leadingPbCross = PaddingBorder(t, node, FlexStartEdge(crossAxis), ownerWidth);
        MeasureMode modeMain = isMainAxisRow ? widthMode : heightMode;
        MeasureMode modeCross = isMainAxisRow ? heightMode : widthMode;
        float pbRow = isMainAxisRow ? pbMain : pbCross;
        float pbColumn = isMainAxisRow ? pbCross : pbMain;

        float availableInnerWidth = AvailableInner(t, node, true, availableWidth - marginAxisRow, pbRow, ownerWidth);
        float availableInnerHeight = AvailableInner(t, node, false, availableHeight - marginAxisColumn, pbColumn, ownerHeight);
        float availableInnerMainDim = isMainAxisRow ? availableInnerWidth : availableInnerHeight;
        float availableInnerCrossDim = isMainAxisRow ? availableInnerHeight : availableInnerWidth;

        float totalMainDim = ComputeFlexBasisForChildren(t, node, availableInnerWidth, availableInnerHeight, widthMode, heightMode, mainAxis, perform);
        bool mainAxisOverflows = modeMain != MeasureMode.Undefined && totalMainDim > availableInnerMainDim;
        if (isNodeFlexWrap && mainAxisOverflows && modeMain == MeasureMode.AtMost)
        {
            modeMain = MeasureMode.Exactly;
        }

        int lineCount = 0;
        float totalLineCrossDim = 0;
        float maxLineMainDim = 0;
        for (int start = t.FirstChild[node]; start >= 0; lineCount++)
        {
            Line line = CalculateFlexLine(t, node, start, ownerWidth, mainAxisOwnerSize, availableInnerWidth, availableInnerMainDim, lineCount);
            start = line.End;
            if (line.Items == 0 && start < 0)
            {
                // only out-of-flow children were left
                if (lineCount > 0)
                {
                    break;
                }
            }

            bool canSkipFlex = !perform && modeCross == MeasureMode.Exactly;
            bool sizeBasedOnContent = false;
            if (modeMain != MeasureMode.Exactly)
            {
                float minInnerWidth = MinDim(t, node, true, ownerWidth) - pbRow;
                float maxInnerWidth = MaxDim(t, node, true, ownerWidth) - pbRow;
                float minInnerHeight = MinDim(t, node, false, ownerHeight) - pbColumn;
                float maxInnerHeight = MaxDim(t, node, false, ownerHeight) - pbColumn;
                float minInnerMainDim = isMainAxisRow ? minInnerWidth : minInnerHeight;
                float maxInnerMainDim = isMainAxisRow ? maxInnerWidth : maxInnerHeight;
                if (!float.IsNaN(minInnerMainDim) && line.SizeConsumed < minInnerMainDim)
                {
                    availableInnerMainDim = minInnerMainDim;
                }
                else if (!float.IsNaN(maxInnerMainDim) && line.SizeConsumed > maxInnerMainDim)
                {
                    availableInnerMainDim = maxInnerMainDim;
                }
                else
                {
                    // classic errata: no legacy stretch behaviour
                    if (line.TotalGrow == 0 || ResolveFlexGrow(t, node) == 0)
                    {
                        availableInnerMainDim = line.SizeConsumed;
                    }

                    sizeBasedOnContent = true;
                }
            }

            if (!sizeBasedOnContent && !float.IsNaN(availableInnerMainDim))
            {
                line.RemainingFreeSpace = availableInnerMainDim - line.SizeConsumed;
            }
            else if (line.SizeConsumed < 0)
            {
                line.RemainingFreeSpace = -line.SizeConsumed;
            }

            if (!canSkipFlex)
            {
                ResolveFlexibleLength(t, node, ref line, mainAxis, mainAxisOwnerSize, availableInnerMainDim, availableInnerCrossDim,
                    availableInnerWidth, availableInnerHeight, mainAxisOverflows, modeCross, perform);
            }

            JustifyMainAxis(t, node, ref line, mainAxis, modeMain, modeCross, mainAxisOwnerSize, ownerWidth, availableInnerMainDim,
                availableInnerCrossDim, availableInnerWidth, perform);

            float containerCrossAxis = availableInnerCrossDim;
            if (modeCross == MeasureMode.Undefined || modeCross == MeasureMode.AtMost)
            {
                containerCrossAxis = BoundAxis(t, node, !isMainAxisRow, line.CrossDim + pbCross, crossAxisOwnerSize, ownerWidth) - pbCross;
            }

            if (!isNodeFlexWrap && modeCross == MeasureMode.Exactly)
            {
                line.CrossDim = availableInnerCrossDim;
            }

            if (!isNodeFlexWrap)
            {
                line.CrossDim = BoundAxis(t, node, !isMainAxisRow, line.CrossDim + pbCross, crossAxisOwnerSize, ownerWidth) - pbCross;
            }

            if (perform)
            {
                for (int c = line.First; c != line.End; c = t.NextSibling[c])
                {
                    if (!InFlow(t, c))
                    {
                        continue;
                    }

                    ref NodeLayout cl = ref t.Node[c];
                    float leadingCrossDim = leadingPbCross;
                    Align alignItem = ChildAlign(t, node, c);
                    if (alignItem == Align.Stretch)
                    {
                        if (!HasDefiniteLength(t, c, !isMainAxisRow, availableInnerCrossDim))
                        {
                            float childMainSize = (isMainAxisRow ? cl.MeasuredW : cl.MeasuredH) + MarginForAxis(t, c, isMainAxisRow, availableInnerWidth);
                            float childCrossSize = line.CrossDim;
                            MeasureMode childMainMode = MeasureMode.Exactly, childCrossMode = MeasureMode.Exactly;
                            ConstrainMaxSizeForMode(t, c, isMainAxisRow, availableInnerMainDim, availableInnerWidth, ref childMainMode, ref childMainSize);
                            ConstrainMaxSizeForMode(t, c, !isMainAxisRow, availableInnerCrossDim, availableInnerWidth, ref childCrossMode, ref childCrossSize);
                            float childWidth = isMainAxisRow ? childMainSize : childCrossSize;
                            float childHeight = isMainAxisRow ? childCrossSize : childMainSize;
                            bool crossAxisDoesNotGrow = t.AlignContent[node] != Align.Stretch && isNodeFlexWrap;
                            MeasureMode childWidthMode = float.IsNaN(childWidth) || (!isMainAxisRow && crossAxisDoesNotGrow) ? MeasureMode.Undefined : MeasureMode.Exactly;
                            MeasureMode childHeightMode = float.IsNaN(childHeight) || (isMainAxisRow && crossAxisDoesNotGrow) ? MeasureMode.Undefined : MeasureMode.Exactly;
                            CalculateLayout(t, c, childWidth, childHeight, childWidthMode, childHeightMode, availableInnerWidth, availableInnerHeight, true);
                        }
                    }
                    else
                    {
                        float remainingCrossDim = containerCrossAxis - ((isMainAxisRow ? cl.MeasuredH : cl.MeasuredW) + MarginForAxis(t, c, !isMainAxisRow, availableInnerWidth));
                        if (alignItem == Align.Center)
                        {
                            leadingCrossDim += remainingCrossDim / 2;
                        }
                        else if (alignItem != Align.FlexStart)
                        {
                            leadingCrossDim += remainingCrossDim;
                        }
                    }

                    cl.PosCross += totalLineCrossDim + leadingCrossDim;
                }
            }

            totalLineCrossDim += line.CrossDim;
            maxLineMainDim = MaxOrDefined(maxLineMainDim, line.MainDim);
            if (start < 0)
            {
                lineCount++;
                break;
            }
        }

        // ---- multi-line content alignment
        if (perform && isNodeFlexWrap)
        {
            float leadPerLine = 0;
            float currentLead = leadingPbCross;
            float extraSpacePerLine = 0;
            float unclampedCrossDim = modeCross == MeasureMode.Exactly
                ? availableInnerCrossDim + pbCross
                : HasDefiniteLength(t, node, !isMainAxisRow, crossAxisOwnerSize)
                    ? ResolvedDim(t, node, !isMainAxisRow, crossAxisOwnerSize)
                    : totalLineCrossDim + pbCross;
            float innerCrossDim = BoundAxis(t, node, !isMainAxisRow, unclampedCrossDim, ownerHeight, ownerWidth) - pbCross;
            float remaining = innerCrossDim - totalLineCrossDim;
            Align alignContent = t.AlignContent[node];
            if (remaining < 0)
            {
                alignContent = alignContent switch
                {
                    Align.Stretch => Align.FlexStart,
                    Align.SpaceBetween => Align.FlexStart,
                    Align.SpaceAround => Align.FlexStart,
                    _ => alignContent,
                };
            }

            switch (alignContent)
            {
                case Align.FlexEnd: currentLead += remaining; break;
                case Align.Center: currentLead += remaining / 2; break;
                case Align.Stretch: extraSpacePerLine = remaining / lineCount; break;
                case Align.SpaceAround:
                    currentLead += remaining / (2 * lineCount);
                    leadPerLine = remaining / lineCount;
                    break;
                case Align.SpaceBetween:
                    if (lineCount > 1)
                    {
                        leadPerLine = remaining / (lineCount - 1);
                    }

                    break;
            }

            int it = t.FirstChild[node];
            for (int li = 0; li < lineCount; li++)
            {
                int lineStart = it;
                float lineHeight = 0;
                for (; it >= 0; it = t.NextSibling[it])
                {
                    if (t.Display[it] == Display.None || t.Position[it] == Position.Absolute)
                    {
                        continue;
                    }

                    if (t.Node[it].Line != li)
                    {
                        break;
                    }

                    lineHeight = MaxOrDefined(lineHeight, (isMainAxisRow ? t.Node[it].MeasuredH : t.Node[it].MeasuredW) + MarginForAxis(t, it, !isMainAxisRow, availableInnerWidth));
                }

                int lineEnd = it;
                lineHeight += extraSpacePerLine;
                for (int c = lineStart; c != lineEnd; c = t.NextSibling[c])
                {
                    if (t.Display[c] == Display.None || t.Position[c] == Position.Absolute)
                    {
                        continue;
                    }

                    ref NodeLayout cl = ref t.Node[c];
                    float childCross = isMainAxisRow ? cl.MeasuredH : cl.MeasuredW;
                    switch (ChildAlign(t, node, c))
                    {
                        case Align.FlexStart:
                            cl.PosCross = currentLead + FlexStartInset(t, c, crossAxis, availableInnerWidth);
                            break;
                        case Align.FlexEnd:
                            cl.PosCross = currentLead + lineHeight - Margin(t, c, FlexEndEdge(crossAxis), availableInnerWidth) - childCross;
                            break;
                        case Align.Center:
                            cl.PosCross = currentLead + (lineHeight - childCross) / 2;
                            break;
                        case Align.Stretch:
                            cl.PosCross = currentLead + Margin(t, c, FlexStartEdge(crossAxis), availableInnerWidth);
                            if (!HasDefiniteLength(t, c, !isMainAxisRow, availableInnerCrossDim))
                            {
                                // as in Yoga: the width takes the main-axis margin, the height the cross-axis margin
                                float childWidth = isMainAxisRow ? cl.MeasuredW + MarginForAxis(t, c, isMainAxisRow, availableInnerWidth) : leadPerLine + lineHeight;
                                float childHeight = !isMainAxisRow ? cl.MeasuredH + MarginForAxis(t, c, !isMainAxisRow, availableInnerWidth) : leadPerLine + lineHeight;
                                if (!(Math.Abs(childWidth - cl.MeasuredW) < 0.0001f && Math.Abs(childHeight - cl.MeasuredH) < 0.0001f))
                                {
                                    CalculateLayout(t, c, childWidth, childHeight, MeasureMode.Exactly, MeasureMode.Exactly, availableInnerWidth, availableInnerHeight, true);
                                }
                            }

                            break;
                    }
                }

                currentLead += leadPerLine + lineHeight;
            }
        }

        // ---- final size
        ref NodeLayout nl = ref t.Node[node];
        nl.MeasuredW = BoundAxis(t, node, true, availableWidth - marginAxisRow, ownerWidth, ownerWidth);
        nl.MeasuredH = BoundAxis(t, node, false, availableHeight - marginAxisColumn, ownerHeight, ownerWidth);
        if (modeMain == MeasureMode.Undefined || (t.Overflow[node] != Overflow.Hidden || true) && modeMain == MeasureMode.AtMost)
        {
            float v = BoundAxis(t, node, isMainAxisRow, maxLineMainDim, mainAxisOwnerSize, ownerWidth);
            if (isMainAxisRow)
            {
                nl.MeasuredW = v;
            }
            else
            {
                nl.MeasuredH = v;
            }
        }

        if (modeCross == MeasureMode.Undefined || modeCross == MeasureMode.AtMost)
        {
            float v = BoundAxis(t, node, !isMainAxisRow, totalLineCrossDim + pbCross, crossAxisOwnerSize, ownerWidth);
            if (isMainAxisRow)
            {
                nl.MeasuredH = v;
            }
            else
            {
                nl.MeasuredW = v;
            }
        }

        if (!perform)
        {
            return;
        }

        float measuredMain = isMainAxisRow ? nl.MeasuredW : nl.MeasuredH;
        float measuredCross = isMainAxisRow ? nl.MeasuredH : nl.MeasuredW;
        bool reverse = IsReverse(mainAxis);
        bool wrapReverse = t.Wrap[node] == Wrap.WrapReverse;
        for (int c = t.FirstChild[node]; c >= 0; c = t.NextSibling[c])
        {
            if (!InFlow(t, c))
            {
                continue;
            }

            ref NodeLayout cl = ref t.Node[c];
            float childMain = isMainAxisRow ? cl.MeasuredW : cl.MeasuredH;
            float childCross = isMainAxisRow ? cl.MeasuredH : cl.MeasuredW;
            float cross = wrapReverse ? measuredCross - cl.PosCross - childCross : cl.PosCross;
            float main = reverse ? measuredMain - childMain - cl.PosMain : cl.PosMain;
            if (isMainAxisRow)
            {
                t.LayoutX[c] = main;
                t.LayoutY[c] = cross;
            }
            else
            {
                t.LayoutX[c] = cross;
                t.LayoutY[c] = main;
            }
        }

        // ---- absolute children
        MeasureMode absWidthMode = isMainAxisRow ? modeMain : modeCross;
        for (int c = t.FirstChild[node]; c >= 0; c = t.NextSibling[c])
        {
            if (t.Display[c] != Display.None && t.Position[c] == Position.Absolute)
            {
                LayoutAbsoluteChild(t, node, c, availableInnerWidth, availableInnerHeight, absWidthMode);
            }
        }
    }

    /// <summary>Yoga's computeFlexStartPosition: the inset on the flex-start edge (0 when not set).</summary>
    private static float FlexStartInset(UiTree t, int c, FlexDirection axis, float axisSize) =>
        InsetValue(t, c, FlexStartEdge(axis), axisSize);

    // ================================================================== absolute children (classic errata)

    private static void LayoutAbsoluteChild(UiTree t, int node, int child, float cbWidth, float cbHeight, MeasureMode widthMode)
    {
        FlexDirection mainAxis = t.Direction[node];
        FlexDirection crossAxis = CrossOf(mainAxis);
        bool isMainAxisRow = IsRow(mainAxis);
        float childWidth = float.NaN, childHeight = float.NaN;
        float marginRow = MarginForAxis(t, child, true, cbWidth);
        float marginColumn = MarginForAxis(t, child, false, cbWidth);
        ref NodeLayout pl = ref t.Node[node];
        ref NodeLayout cl = ref t.Node[child];

        if (HasDefiniteLength(t, child, true, cbWidth))
        {
            childWidth = ResolvedDim(t, child, true, cbWidth) + marginRow;
        }
        else if (InsetDefined(t, child, Edge.Left) && InsetDefined(t, child, Edge.Right))
        {
            childWidth = pl.MeasuredW - (Border(t, node, Edge.Left) + Border(t, node, Edge.Right)) -
                         (InsetValue(t, child, Edge.Left, cbWidth) + InsetValue(t, child, Edge.Right, cbWidth));
            childWidth = BoundAxis(t, child, true, childWidth, cbWidth, cbWidth);
        }

        if (HasDefiniteLength(t, child, false, cbHeight))
        {
            childHeight = ResolvedDim(t, child, false, cbHeight) + marginColumn;
        }
        else if (InsetDefined(t, child, Edge.Top) && InsetDefined(t, child, Edge.Bottom))
        {
            childHeight = pl.MeasuredH - (Border(t, node, Edge.Top) + Border(t, node, Edge.Bottom)) -
                          (InsetValue(t, child, Edge.Top, cbHeight) + InsetValue(t, child, Edge.Bottom, cbHeight));
            childHeight = BoundAxis(t, child, false, childHeight, cbHeight, cbWidth);
        }

        if (float.IsNaN(childWidth) || float.IsNaN(childHeight))
        {
            MeasureMode wm = float.IsNaN(childWidth) ? MeasureMode.Undefined : MeasureMode.Exactly;
            MeasureMode hm = float.IsNaN(childHeight) ? MeasureMode.Undefined : MeasureMode.Exactly;
            if (!isMainAxisRow && float.IsNaN(childWidth) && widthMode != MeasureMode.Undefined && !float.IsNaN(cbWidth) && cbWidth > 0)
            {
                childWidth = cbWidth;
                wm = MeasureMode.AtMost;
            }

            CalculateLayout(t, child, childWidth, childHeight, wm, hm, cbWidth, cbHeight, false);
            childWidth = cl.MeasuredW + marginRow;
            childHeight = cl.MeasuredH + marginColumn;
        }

        CalculateLayout(t, child, childWidth, childHeight, MeasureMode.Exactly, MeasureMode.Exactly, cbWidth, cbHeight, true);
        PositionAbsolute(t, node, child, mainAxis, true, cbWidth, cbHeight);
        PositionAbsolute(t, node, child, crossAxis, false, cbWidth, cbHeight);
    }

    private static void PositionAbsolute(UiTree t, int node, int child, FlexDirection axis, bool isMainAxis, float cbWidth, float cbHeight)
    {
        bool row = IsRow(axis);
        float cbSize = row ? cbWidth : cbHeight;
        float parentSize = row ? t.Node[node].MeasuredW : t.Node[node].MeasuredH;
        float childSize = row ? t.Node[child].MeasuredW : t.Node[child].MeasuredH;
        int inlineStart = row ? Edge.Left : Edge.Top;
        int inlineEnd = row ? Edge.Right : Edge.Bottom;
        float physical;
        if (InsetDefined(t, child, inlineStart))
        {
            physical = InsetValue(t, child, inlineStart, cbSize) + Border(t, node, inlineStart) + Margin(t, child, inlineStart, cbSize);
        }
        else if (InsetDefined(t, child, inlineEnd))
        {
            physical = parentSize - childSize - Border(t, node, inlineEnd) - Margin(t, child, inlineEnd, cbSize) - InsetValue(t, child, inlineEnd, cbSize);
        }
        else
        {
            // static position: justify-content on the main axis, align-items/self on the cross axis;
            // the classic errata places it against the border, ignoring padding
            int start = FlexStartEdge(axis), end = FlexEndEdge(axis);
            Align place;
            if (isMainAxis)
            {
                place = t.Justify[node] switch
                {
                    Justify.FlexEnd => Align.FlexEnd,
                    Justify.Center or Justify.SpaceAround or Justify.SpaceEvenly => Align.Center,
                    _ => Align.FlexStart,
                };
            }
            else
            {
                place = ChildAlign(t, node, child);
                if (t.Wrap[node] == Wrap.WrapReverse)
                {
                    place = place == Align.FlexEnd ? Align.FlexStart : place != Align.Center ? Align.FlexEnd : place;
                }
            }

            float fromStart;
            if (place == Align.FlexEnd)
            {
                float endPos = Border(t, node, end) + Margin(t, child, end, cbWidth);
                fromStart = parentSize - childSize - endPos;
            }
            else if (place == Align.Center)
            {
                float content = parentSize - Border(t, node, start) - Border(t, node, end);
                float outer = childSize + MarginForAxis(t, child, row, cbWidth);
                fromStart = (content - outer) / 2 + Border(t, node, start) + Margin(t, child, start, cbWidth);
            }
            else
            {
                fromStart = Margin(t, child, start, cbWidth) + Border(t, node, start);
            }

            physical = IsReverse(axis) ? parentSize - childSize - fromStart : fromStart;
        }

        if (row)
        {
            t.LayoutX[child] = physical;
        }
        else
        {
            t.LayoutY[child] = physical;
        }
    }
}
