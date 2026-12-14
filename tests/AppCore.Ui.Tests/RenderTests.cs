using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>Draw list generation: boxes, images, text layout, batches, clipping, transforms, allocations.</summary>
internal static class RenderTests
{
    private sealed class Images : IUiImages
    {
        public readonly Dictionary<int, UiImage> Map = new();

        public bool TryGet(int path, out UiImage image) => Map.TryGetValue(path, out image);
    }

    /// <summary>Every glyph 0.5 em wide; ascent 0.8, descent 0.2, line height 1.25; '…' 1 em.</summary>
    public static UiFont TestFont()
    {
        UiFont f = UiFont.Create("test", 0.8f, 0.2f, 1.25f, 128);
        int g = 0;
        for (int c = 32; c < 127; c++)
        {
            f.SetGlyph(g++, c, 0.5f, c != ' ');
        }

        f.SetGlyph(g, 0x2026, 1f, true);
        f.Texture = 7;
        return f;
    }

    private static (UiTree t, int root) Screen(string uss, string uxml, float w = 400, float h = 300, float scale = 1, Images? images = null)
    {
        var assets = new UiAssets(new MemoryAssetSource().Add("Assets/s.uss", uss).Add("Assets/s.uxml",
            "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"s.uss\" />" + uxml + "</ui:UXML>"));
        var t = new UiTree { Fonts = new UiFontSet(TestFont()) };
        int root = t.Create();
        t.SetSize(root, Length.Px(w), Length.Px(h));
        Uxml.CloneTree(t, root, assets.LoadUxml("Assets/s.uxml")!, assets, UiElementRegistry.CreateDefault());
        UiStyle.Update(t, root);
        UiLayout.Run(t, root, w, h, scale);
        return (t, root);
    }

    public static unsafe void Register()
    {
        Program.Add("render: quad and batch match the native layout", () =>
        {
            Assert.True(sizeof(UiQuad) == 144, "UiQuad is " + sizeof(UiQuad) + " bytes");
            Assert.True(sizeof(UiBatch) == 32, "UiBatch is " + sizeof(UiBatch) + " bytes");
        });

        Program.Add("render: a draw hook adds its own quads in the element's space", () =>
        {
            var (t, root) = Screen(".b { position: absolute; left: 10px; top: 20px; width: 100px; height: 50px; opacity: 0.5; }", "<ui:VisualElement class=\"b\" />");
            int b = t.FirstChild[root];
            var hook = new Tiles();
            t.SetDrawHook(b, hook, 3);
            var list = new UiDrawList();
            new UiRenderer().Build(t, root, list);
            Assert.True(hook.Key == 3 && hook.W == 100 && hook.H == 50, "called with its key and the element's box");
            Assert.True(list.QuadCount == 2 && list.Quads[0].Kind == UiQuadKind.Image && list.Quads[1].Kind == UiQuadKind.Box, "an image and a box, got " + list.QuadCount);
            UiQuad q = list.Quads[0];
            Assert.True(q.Tx == 10 + 5 && q.Ty == 20 && q.U1 == 0.5f && q.Aux == UiQuadKind.HardRight, "placed in the element, uv and hard edge");
            Assert.True((q.Fill >> 24) == 128, "faded with the element's opacity");
            Assert.True(list.BatchCount == 1 && list.Batches[0].Texture == 9, "the image's texture, the box joins its batch");
        });

        Program.Add("render: a tilted element is drawn and hit in perspective", () =>
        {
            var (t, root) = Screen(".board { position: absolute; left: 50px; top: 50px; width: 200px; height: 100px; background-color: red;"
                                   + " transform-origin: 50% 100%; } .cell { width: 20px; height: 20px; background-color: blue; }",
                "<ui:VisualElement class=\"board\"><ui:VisualElement class=\"cell\" /></ui:VisualElement>");
            int board = t.FirstChild[root], cell = t.FirstChild[board];
            t.SetTilt(board, 400, 30, 0);
            var list = new UiDrawList();
            new UiRenderer().Build(t, root, list);
            UiQuad q = list.Quads[0];
            Assert.True(q.Px == 0 && q.Py != 0, "rotate-x: a projective row in y only, got " + q.Px + ", " + q.Py);
            UiAffine m = UiHit.ToRoot(t, board);
            float topW = m.X(200, 0) - m.X(0, 0), bottomW = m.X(200, 100) - m.X(0, 100);
            Assert.Near(200, bottomW, "the bottom edge (the axis) keeps its width", 1e-3f);
            Assert.True(topW < bottomW - 10 && m.Y(0, 0) > 50 + 1, "the top leans away: narrower and lower, " + topW + " at y " + m.Y(0, 0));
            // the top-left cell: its middle on screen, back through the perspective
            float sx = UiHit.ToRoot(t, cell).X(10, 10), sy = UiHit.ToRoot(t, cell).Y(10, 10);
            Assert.True(UiHit.Pick(t, root, sx, sy) == cell, "the cell's projected middle hits the cell");
            Assert.True(UiHit.Pick(t, root, 52, 52) != board && UiHit.Pick(t, root, 52, 52) != cell, "the corner cut off by the perspective hits nothing of the board");
            UiHit.ToLocal(t, cell, sx, sy, out float lx, out float ly);
            Assert.Near(10, lx, "back to local x", 1e-2f);
            Assert.Near(10, ly, "back to local y", 1e-2f);
            t.ClearTilt(board);
            list.Clear();
            new UiRenderer().Build(t, root, list);
            Assert.True(list.Quads[0].Px == 0 && list.Quads[0].Py == 0, "untilted: affine again");
        });

        Program.Add("render: box with radii, borders and opacity", () =>
        {
            var (t, root) = Screen(".b { width: 100px; height: 40px; background-color: rgb(255, 0, 0); border-radius: 4px 8px 200px 0;"
                                   + " border-width: 1px 2px 3px 4px; border-color: blue; opacity: 0.5; }"
                                   + ".none { display: none; } .hidden { visibility: hidden; width: 10px; height: 10px; } .hidden > .kid { visibility: visible; background-color: white; width: 5px; height: 5px; }",
                "<ui:VisualElement class=\"b\" /><ui:VisualElement class=\"none b\" /><ui:VisualElement class=\"hidden b\"><ui:VisualElement class=\"kid\" /></ui:VisualElement>");
            var list = new UiDrawList();
            var r = new UiRenderer();
            r.Build(t, root, list);
            Assert.True(list.QuadCount == 2, "the box and the visible child of a hidden element, got " + list.QuadCount);
            UiQuad q = list.Quads[0];
            Assert.True(q.W == 100 && q.H == 40 && q.Kind == UiQuadKind.Box, "size");
            // too large radii scale down together (CSS): f = min(100/12, 100/200, 40/4, 40/208) = 40/208
            float f = 40f / 208f;
            Assert.Near(4 * f, q.Radius[0], "tl", 1e-4f);
            Assert.Near(8 * f, q.Radius[1], "tr", 1e-4f);
            Assert.Near(200 * f, q.Radius[2], "br", 1e-3f);
            Assert.True(q.Radius[3] == 0, "bl");
            Assert.True(q.Border[0] == 4 && q.Border[1] == 1 && q.Border[2] == 2 && q.Border[3] == 3, "border widths l t r b");
            Assert.True(q.Fill == (255u | (128u << 24)), "red at half opacity: " + q.Fill.ToString("x8"));
            Assert.True(q.BorderColor[0] == (0xff0000u | (128u << 24)), "blue border at half opacity");
            Assert.True(list.BatchCount == 1, "one batch");
        });

        Program.Add("render: pair kerning from atlas JSON", () =>
        {
            const string json = "{\"atlas\":{\"type\":\"mtsdf\",\"distanceRange\":6,\"size\":32,\"width\":64,\"height\":64,\"yOrigin\":\"top\"},"
                                + "\"metrics\":{\"emSize\":1,\"lineHeight\":1.25,\"ascender\":-0.8,\"descender\":0.2},"
                                + "\"glyphs\":[{\"unicode\":65,\"advance\":0.6},{\"unicode\":86,\"advance\":0.6},{\"unicode\":111,\"advance\":0.5}],"
                                + "\"kerning\":[{\"unicode1\":65,\"unicode2\":86,\"advance\":-0.1},{\"unicode1\":86,\"unicode2\":111,\"advance\":-0.05},"
                                + "{\"unicode1\":65,\"unicode2\":120,\"advance\":-0.2}]}";
            UiFont f = UiFont.FromMsdfJson("k", System.Text.Encoding.UTF8.GetBytes(json));
            int a = f.Find('A'), v = f.Find('V'), o = f.Find('o');
            Assert.True(f.HasKerning, "kerning loaded");
            Assert.Near(-0.1f, f.Kerning(a, v), "A V");
            Assert.Near(-0.05f, f.Kerning(v, o), "V o");
            Assert.True(f.Kerning(v, a) == 0 && f.Kerning(a, o) == 0 && f.Kerning(-1, a) == 0, "pairs are ordered; missing pairs are 0");
            var st = new UiTextStyle(f, 10, 0, 0, 0, false);
            Assert.Near(15.5f, UiText.Width("AVo", st), "width adds the pair adjustments: " + UiText.Width("AVo", st));
        });

        Program.Add("render: text layout, alignment, wrap and ellipsis", () =>
        {
            var st = new UiTextStyle(TestFont(), 10, 0, 0, 0, true);
            var layout = new UiTextLayout();
            UiText.Break("aaaa bbbb cc", st, 30, layout);
            Assert.True(layout.Count == 3 && layout.Lines[0].End == 5 && layout.Lines[1].Start == 5, "wraps at spaces: " + layout.Count);
            Assert.Near(20, layout.Lines[0].Width, "trailing space not counted");
            Assert.Near(37.5f, layout.Height, "three lines of 12.5");
            UiText.Break("aaaaaaaaaaaa", st, 25, layout);
            Assert.True(layout.Count == 1, "a long word does not break, it overflows (UI Toolkit): " + layout.Count);
            UiText.Break("one\ntwo", st, float.PositiveInfinity, layout);
            Assert.True(layout.Count == 2, "newline");

            var (t, root) = Screen("Label { width: 100px; height: 40px; font-size: 10px; -unity-text-align: middle-center; }"
                                   + ".cut { white-space: nowrap; text-overflow: ellipsis; overflow: hidden; width: 30px; }"
                                   + ".auto { width: auto; height: auto; align-self: flex-start; }",
                "<ui:Label name=\"a\" text=\"abcd\" /><ui:Label name=\"b\" class=\"cut\" text=\"abcdefghij\" /><ui:Label name=\"c\" class=\"auto\" text=\"abc\" />");
            var list = new UiDrawList();
            new UiRenderer().Build(t, root, list);
            int a = t.FindByName(root, "a"), c = t.FindByName(root, "c");
            Assert.Near(15, t.LayoutW[c], "auto-sized label measures its text (3 × 5)");
            Assert.Near(13, t.LayoutH[c], "and one line, rounded up to a whole pixel");
            int glyphs = 0, first = -1, ell = 0;
            for (int i = 0; i < list.QuadCount; i++)
            {
                if (list.Quads[i].Kind == UiQuadKind.Glyph)
                {
                    glyphs++;
                    first = first < 0 ? i : first;
                    ell += list.Quads[i].W == 10 ? 1 : 0;
                }
            }

            Assert.True(ell == 1, "one ellipsis glyph");
            Assert.True(glyphs == 4 + 4 + 1 + 3, "abcd + abcd… (30 px: 4 letters + ellipsis 10 px) + abc, got " + glyphs);
            Assert.Near(40, list.Quads[first].X + list.Quads[first].Tx, "centred: (100 − 4 × 5) / 2", 0.01f);
            Assert.True(list.Quads[first].Ty + list.Quads[first].Y > t.AbsY[a] && list.Quads[first].Ty + list.Quads[first].Y < t.AbsY[a] + 40, "inside the label");
        });

        Program.Add("render: batches split by texture, boxes join any batch, clip from overflow: hidden", () =>
        {
            var images = new Images();
            images.Map[UiNames.Intern("/Assets/a.png")] = new UiImage(11, 32, 32);
            var (t, root) = Screen(".img { width: 50px; height: 50px; background-image: url(\"/Assets/a.png\"); }"
                                   + ".box { width: 10px; height: 10px; background-color: red; }"
                                   + ".clip { overflow: hidden; width: 20px; height: 20px; margin-left: 5px; border-width: 1px; }",
                "<ui:VisualElement class=\"img\" /><ui:Label text=\"x\" /><ui:VisualElement class=\"box\" /><ui:VisualElement class=\"clip\"><ui:VisualElement class=\"box\" /></ui:VisualElement><ui:Label text=\"y\" />",
                scale: 2);
            var list = new UiDrawList();
            new UiRenderer { Scale = 2, Images = images }.Build(t, root, list);
            Assert.True(list.BatchCount == 4, "image batch, then text batch (box joins it), then a clipped one, then text again: " + Batches(list));
            Assert.True(list.Batches[0].Texture == 11 && list.Batches[1].Texture == 7, "textures");
            UiBatch clipped = list.Batches[2];
            Assert.True(clipped.ClipW == 36 && clipped.ClipH == 36 && clipped.ClipX == 12, "clip = padding box in pixels at scale 2: " + Batches(list));
        });

        Program.Add("render: background image size, position and 9-slice", () =>
        {
            var images = new Images();
            images.Map[UiNames.Intern("/a.png")] = new UiImage(3, 100, 50);
            var (t, root) = Screen(".cover { width: 50px; height: 50px; background-image: url('/a.png'); -unity-background-scale-mode: scale-and-crop; }"
                                   + ".fit { width: 50px; height: 50px; background-image: url('/a.png'); -unity-background-scale-mode: scale-to-fit; }"
                                   + ".nine { width: 200px; height: 80px; background-image: url('/a.png'); -unity-slice-left: 10; -unity-slice-right: 10; -unity-slice-top: 5; -unity-slice-bottom: 5; }",
                "<ui:VisualElement class=\"cover\" /><ui:VisualElement class=\"fit\" /><ui:VisualElement class=\"nine\" />", images: images);
            var list = new UiDrawList();
            new UiRenderer { Images = images }.Build(t, root, list);
            Assert.True(list.QuadCount == 1 + 1 + 9, "cover, fit, nine slices: " + list.QuadCount);
            UiQuad cover = list.Quads[0];
            Assert.True(cover.W == 50 && cover.H == 50, "cover fills the box");
            Assert.Near(0.25f, cover.U0, "cropped left quarter", 1e-4f);
            Assert.Near(0.75f, cover.U1, "cropped right quarter", 1e-4f);
            UiQuad fit = list.Quads[1];
            Assert.True(fit.W == 50 && fit.H == 25 && fit.Y == 12.5f, "fit keeps the aspect, centred");
            UiQuad corner = list.Quads[2], middle = list.Quads[6];
            Assert.True(corner.W == 10 && corner.H == 5 && corner.U1 == 0.1f, "corner keeps its texel size");
            Assert.True(middle.W == 180 && middle.H == 70, "the middle stretches");
        });

        Program.Add("render: transforms", () =>
        {
            var (t, root) = Screen(".r { width: 20px; height: 10px; rotate: 90deg; background-color: red; translate: 5px 0; }"
                                   + ".s { width: 20px; height: 10px; scale: 2 2; transform-origin: left top; background-color: red; }",
                "<ui:VisualElement class=\"r\" /><ui:VisualElement class=\"s\" />");
            var list = new UiDrawList();
            new UiRenderer().Build(t, root, list);
            UiQuad r = list.Quads[0], s = list.Quads[1];
            Assert.Near(0, r.M00, "cos 90", 1e-5f);
            Assert.Near(-1, r.M01, "-sin 90", 1e-5f);
            // the centre (10, 5) stays at the centre, moved by translate
            Assert.Near(15, r.M00 * 10 + r.M01 * 5 + r.Tx, "centre x", 1e-3f);
            Assert.Near(5, r.M10 * 10 + r.M11 * 5 + r.Ty, "centre y", 1e-3f);
            Assert.True(s.M00 == 2 && s.M11 == 2 && s.Ty == 10, "scale about the top-left corner");
        });

        Program.Add("render: no allocations when rebuilding", () =>
        {
            var (t, root) = Screen(".row { flex-direction: row; } Label { font-size: 12px; } .row > VisualElement { width: 10px; height: 10px; background-color: red; border-radius: 3px; }",
                string.Concat(System.Linq.Enumerable.Repeat("<ui:VisualElement class=\"row\"><ui:VisualElement /><ui:Label text=\"Some text here\" /><ui:VisualElement /></ui:VisualElement>", 50)), 400, 2000);
            var list = new UiDrawList();
            var r = new UiRenderer();
            for (int i = 0; i < 300; i++)
            {
                r.Build(t, root, list); // warm up (tiered JIT allocates while promoting methods)
            }

            var sw = new System.Diagnostics.Stopwatch();
            long before = GC.GetAllocatedBytesForCurrentThread();
            sw.Start();
            for (int i = 0; i < 100; i++)
            {
                r.Build(t, root, list);
            }

            double us = sw.Elapsed.TotalMilliseconds * 10;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine($"  draw list of {t.AliveCount} elements ({list.QuadCount} quads): {us:F0} us");
            Assert.True(bytes == 0, $"rebuild allocated {bytes} bytes");
        });

        Program.Add("render: pilot screens (PILOT_DIR, report)", () =>
        {
            string? dir = Environment.GetEnvironmentVariable("PILOT_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(Path.Combine(dir, "Assets")))
            {
                return;
            }

            var assets = new UiAssets(new DirectoryAssetSource(dir));
            var registry = UiElementRegistry.CreateDefault();
            var list = new UiDrawList();
            var renderer = new UiRenderer { Scale = 1 };
            int quads = 0, batches = 0, docs = 0;
            foreach (string f in Directory.EnumerateFiles(Path.Combine(dir, "Assets"), "*.uxml", SearchOption.AllDirectories))
            {
                UxmlAsset? a = assets.LoadUxml(Path.GetRelativePath(dir, f).Replace('\\', '/'));
                if (a == null)
                {
                    continue;
                }

                var t = new UiTree(512) { Fonts = new UiFontSet(TestFont()) };
                int root = t.Create();
                t.SetSize(root, Length.Px(1080), Length.Px(1920));
                Uxml.CloneTree(t, root, a, assets, registry);
                UiStyle.Update(t, root);
                UiLayout.Run(t, root, 1080, 1920, 1);
                renderer.Build(t, root, list);
                quads += list.QuadCount;
                batches += list.BatchCount;
                docs++;
            }

            Console.WriteLine($"  pilot draw lists: {docs} screens, {quads} quads, {batches} batches (no images loaded)");
        });
    }

    private static string Batches(UiDrawList l)
    {
        var parts = new List<string>();
        for (int i = 0; i < l.BatchCount; i++)
        {
            UiBatch b = l.Batches[i];
            parts.Add($"[{b.First}+{b.Count} tex {b.Texture} clip {b.ClipX},{b.ClipY} {b.ClipW}x{b.ClipH}]");
        }

        return string.Join(" ", parts);
    }

    private sealed class Tiles : IUiDrawHook
    {
        public int Key;
        public float W, H;

        public void Draw(int key, ref UiPaint paint)
        {
            Key = key;
            W = paint.Width;
            H = paint.Height;
            paint.Image(new UiImage(9, 64, 64), 5, 0, 20, 20, 0, 0, 0.5f, 1, Color4.White, UiQuadKind.HardRight);
            paint.Rect(0, 30, 10, 10, Color4.White);
        }
    }
}
