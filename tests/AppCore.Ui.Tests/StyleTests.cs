using System;
using System.Collections.Generic;
using System.IO;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>USS parsing and the cascade: precedence, inheritance, variables, shorthands, dirty tracking.</summary>
internal static class StyleTests
{
    public static void Register()
    {
        Program.Add("uss: parse rules, selectors and values", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                /* comment */
                .a, Label.b > #c:hover { width: 10px; color: rgb(255, 0, 0); }
                .d .e { margin: 1px 2px; background-color: #0f08; }
                """);
            Assert.True(s.Diagnostics.Count == 0, Diags(s));
            Assert.True(s.RuleCount == 2, "two rules");
            Assert.True(s.SelectorCount == 3, "three complex selectors");
            Assert.True((s.PseudoUsed & PseudoState.Hover) != 0, "hover is used");
        });

        Program.Add("uss: errors become diagnostics, the rest still applies", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .a { width: 10qq; height: 5px; unknown-prop: 1; }
                .b + .c { color: red; }
                .d { color: red; flex-grow: 2 }
                @media screen { .x { color: blue; } }
                """);
            Assert.True(s.HasErrors, "has errors");
            Assert.True(s.RuleCount == 2, "the rule with an unsupported combinator is dropped, got " + s.RuleCount);
            Assert.True(s.Diagnostics.Count == 4, "four diagnostics:\n" + Diags(s));
            Assert.True(s.Diagnostics[0].Line == 1, "line of the bad unit");
            Assert.True(s.Diagnostics[2].Line == 2, "line of the dropped rule");

            var (t, root, el) = One(s, "a");
            Assert.Near(5, t.Height[el].Value, "height still applies");
            Assert.True(t.Width[el].IsAuto, "bad width is ignored");
        });

        Program.Add("uss: urls — relative, project://, the files a sheet needs", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .a { background-image: url("../Art/cloth.jpg"); }
                .b { -unity-font: url("project://database/Assets/Fonts/Main.ttf?fileID=1&guid=x&type=3#Main"); }
                .c { background-image: url("/Assets/Abs.png"); -unity-font-definition: resource("Fonts/Res"); }
                .d { background-image: url("unity-theme://default"); }
                """, "Assets/App/Styles/main.uss");
            var urls = new List<string>(s.Urls());
            Assert.True(urls.Contains("Assets/App/Art/cloth.jpg"), "relative to the sheet: " + string.Join(", ", urls));
            Assert.True(urls.Contains("Assets/Fonts/Main.ttf"), "project://database/… without query and fragment");
            Assert.True(urls.Contains("Assets/Abs.png") && urls.Count == 3, "absolute; resource() and other schemes are not files to ship");
        });

        Program.Add("uss: value forms", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                @import url("/Assets/Theme.uss");
                .a {
                    color: #abc; background-color: #11223380; border-left-color: tomato; border-top-color: transparent;
                    width: 50%; height: 12; max-width: none; min-width: 10px !important;
                    font-size: 1.5e1px; opacity: .5; rotate: 1.5708rad; transition-duration: 0;
                    background-image: url('/Assets/a b.png'); -unity-font-definition: resource("Fonts/Main");
                    -unity-slice-left: 4; -unity-slice-scale: 2px;
                }
                .a:selected { width: 1px; }
                """);
            Assert.True(s.Imports.Count == 1 && s.Imports[0] == "/Assets/Theme.uss", "@import collected");
            Assert.True(s.Diagnostics.Count == 1 && s.Diagnostics[0].Severity == DiagnosticSeverity.Warning, "only the !important warning:\n" + Diags(s));
            var (t, root, el) = One(s, "a");
            Assert.True(t.Color[el] == Color4.FromBytes(0xaa, 0xbb, 0xcc), "#abc");
            Assert.True(t.BackgroundColor[el] == Color4.FromBytes(0x11, 0x22, 0x33, 0x80 / 255f), "#rrggbbaa");
            Assert.True(t.BorderColor[el * 4 + Edge.Left] == Color4.FromBytes(255, 99, 71), "named colour");
            Assert.True(t.BorderColor[el * 4 + Edge.Top] == Color4.Clear, "transparent");
            Assert.True(t.Width[el].Unit == Unit.Percent && t.Width[el].Value == 50, "percent");
            Assert.Near(12, t.Height[el].Value, "a bare number is px");
            Assert.True(t.MaxWidth[el].IsAuto, "none");
            Assert.Near(10, t.MinWidth[el].Value, "!important is dropped, the value kept");
            Assert.Near(15, t.FontSize[el], "exponent");
            Assert.Near(0.5f, t.Opacity[el], "leading dot");
            Assert.Near(90, t.Rotate[el], "radians", 0.01f);
            Assert.True(UiNames.Get(t.BackgroundImage[el]) == "/Assets/a b.png", "url path");
            Assert.True(UiNames.Get(t.FontDefinition[el]) == "Fonts/Main", "resource path");
            Assert.True(t.Slice[el * 4 + Edge.Left] == 4 && t.SliceScale[el] == 2, "9-slice");
            t.SetPseudoState(el, PseudoState.Checked, true);
            UiStyle.Update(t, root);
            Assert.Near(1, t.Width[el].Value, ":selected is :checked");
        });

        Program.Add("cascade: specificity, then source order", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .x.y { width: 30px; }
                .x { width: 10px; height: 1px; }
                .y { width: 20px; height: 2px; }
                #n { height: 50px; }
                Label { height: 60px; }
                """);
            var (t, root, el) = One(s, "x", "y");
            Assert.Near(30, t.Width[el].Value, ".x.y beats later single classes");
            Assert.Near(2, t.Height[el].Value, "same specificity: the later rule wins");
            t.SetElementName(el, "n");
            t.SetTypeName(el, "Label");
            UiStyle.Update(t, root);
            Assert.Near(50, t.Height[el].Value, "#name beats classes");
        });

        Program.Add("cascade: sheet closer to the element wins ties; theme tier loses to regular", () =>
        {
            UiStyleSheet outer = UssParser.Parse(".x { width: 10px; } .x.y { height: 7px; }");
            UiStyleSheet inner = UssParser.Parse(".x { width: 20px; }");
            UiStyleSheet theme = UssParser.Parse(".x.y.z { height: 99px; color: blue; }");
            theme.Tier = SheetTier.Theme;
            var t = new UiTree();
            int root = t.Create();
            int mid = t.Create();
            int el = t.Create();
            t.AppendChild(root, mid);
            t.AppendChild(mid, el);
            t.AddStyleSheet(root, outer);
            t.AddStyleSheet(root, theme);
            t.AddStyleSheet(mid, inner);
            t.AddClass(el, "x");
            t.AddClass(el, "y");
            t.AddClass(el, "z");
            UiStyle.Update(t, root);
            Assert.Near(20, t.Width[el].Value, "inner sheet wins at equal specificity");
            Assert.Near(7, t.Height[el].Value, "regular beats theme despite lower specificity");
            Assert.True(t.Color[el] == new Color4(0, 0, 1, 1), "theme still applies where nothing overrides it");
        });

        Program.Add("cascade: inline style beats rules", () =>
        {
            UiStyleSheet s = UssParser.Parse("#n.x { width: 10px; }");
            var (t, root, el) = One(s, "x");
            t.SetElementName(el, "n");
            t.SetInlineStyle(el, UssParser.ParseInline("width: 25px; height: 3px"));
            UiStyle.Update(t, root);
            Assert.Near(25, t.Width[el].Value, "inline wins");
            Assert.Near(3, t.Height[el].Value, "inline height");
        });

        Program.Add("cascade: descendant and child combinators", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .a .c { width: 1px; }
                .a > .c { height: 2px; }
                .b > .a .c { min-width: 3px; }
                """);
            var t = new UiTree();
            int root = t.Create();
            int a = t.Create();
            int mid = t.Create();
            int c = t.Create();
            t.AppendChild(root, a);
            t.AppendChild(a, mid);
            t.AppendChild(mid, c);
            t.AddStyleSheet(root, s);
            t.AddClass(root, "b");
            t.AddClass(a, "a");
            t.AddClass(c, "c");
            UiStyle.Update(t, root);
            Assert.Near(1, t.Width[c].Value, "descendant");
            Assert.True(t.Height[c].IsAuto, "not a direct child");
            Assert.Near(3, t.MinWidth[c].Value, "three-part selector");
            t.AppendChild(a, c); // now a direct child
            UiStyle.Update(t, root);
            Assert.Near(2, t.Height[c].Value, "direct child after the move");
        });

        Program.Add("cascade: inherited and non-inherited properties", () =>
        {
            UiStyleSheet s = UssParser.Parse(".p { color: #ff0000; font-size: 20px; background-color: blue; -unity-text-align: middle-center; } .k { font-size: 50%; }");
            var (t, root, el) = One(s, "p");
            int kid = t.Create();
            t.AppendChild(el, kid);
            t.AddClass(kid, "k");
            UiStyle.Update(t, root);
            Assert.True(t.Color[kid] == new Color4(1, 0, 0, 1), "colour is inherited");
            Assert.Near(10, t.FontSize[kid], "50% of the parent font size");
            Assert.True(t.TextAlign[kid] == TextAnchor.MiddleCenter, "text align is inherited");
            Assert.True(t.BackgroundColor[kid] == Color4.Clear, "background is not inherited");
            Assert.True(t.Color[root] == Color4.Black && Math.Abs(t.FontSize[root] - 14) < 1e-4, "initial text style");
        });

        Program.Add("cascade: variables, scoped overrides and fallbacks", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                :root { --c-text: rgb(10, 20, 30); --r: 15px; --pad: var(--r); }
                .sheet { --c-text: rgb(46, 37, 26); }
                .label { color: var(--c-text); border-radius: var(--r); padding: var(--pad) 2px; width: var(--missing, 33px); }
                .broken { height: var(--missing); }
                """);
            var t = new UiTree();
            int root = t.Create();
            int sheetEl = t.Create();
            int inSheet = t.Create();
            int outside = t.Create();
            t.AppendChild(root, sheetEl);
            t.AppendChild(sheetEl, inSheet);
            t.AppendChild(root, outside);
            t.AddStyleSheet(root, s);
            t.AddClass(sheetEl, "sheet");
            t.AddClass(inSheet, "label");
            t.AddClass(outside, "label");
            t.AddClass(outside, "broken");
            UiStyle.Update(t, root);
            Assert.True(t.Color[outside] == Color4.FromBytes(10, 20, 30), "root palette: " + t.Color[outside]);
            Assert.True(t.Color[inSheet] == Color4.FromBytes(46, 37, 26), "palette overridden inside .sheet: " + t.Color[inSheet]);
            Assert.Near(15, t.BorderRadius[inSheet * 4].Value, "var in a shorthand");
            Assert.Near(15, t.Padding[inSheet * 4 + Edge.Top].Value, "var that refers to a var");
            Assert.Near(2, t.Padding[inSheet * 4 + Edge.Left].Value, "rest of the shorthand");
            Assert.Near(33, t.Width[inSheet].Value, "fallback");
            Assert.True(t.Height[outside].IsAuto, "unresolvable var is dropped");
            Assert.True(UiStyle.TryGetColor(t, inSheet, UiNames.Intern("--c-text"), out Color4 c) && c == Color4.FromBytes(46, 37, 26), "custom read");

            // Changing the palette scope restyles the subtree.
            t.RemoveClass(sheetEl, "sheet");
            UiStyle.Update(t, root);
            Assert.True(t.Color[inSheet] == Color4.FromBytes(10, 20, 30), "back to the root palette");
        });

        Program.Add("cascade: pseudo-classes and :root", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .btn { width: 10px; }
                .btn:hover { width: 20px; }
                .btn:hover .label { color: red; }
                .btn:disabled { opacity: 0.5; }
                .btn:enabled { height: 4px; }
                :root { min-height: 1px; }
                """);
            var (t, root, btn) = One(s, "btn");
            int label = t.Create();
            t.AppendChild(btn, label);
            t.AddClass(label, "label");
            UiStyle.Update(t, root);
            Assert.Near(10, t.Width[btn].Value, "normal");
            Assert.Near(4, t.Height[btn].Value, ":enabled");
            Assert.Near(1, t.MinHeight[root].Value, ":root is the element the sheet is attached to");
            Assert.True(t.MinHeight[btn].IsAuto, ":root does not match descendants");

            t.SetPseudoState(btn, PseudoState.Hover, true);
            UiStyle.Update(t, root);
            Assert.Near(20, t.Width[btn].Value, "hover");
            Assert.True(t.Color[label] == new Color4(1, 0, 0, 1), "child styled by the parent's hover");

            t.SetPseudoState(btn, PseudoState.Hover, false);
            t.SetPseudoState(btn, PseudoState.Disabled, true);
            UiStyle.Update(t, root);
            Assert.Near(10, t.Width[btn].Value, "hover off");
            Assert.True(t.Color[label] == Color4.Black, "child back to inherited black");
            Assert.Near(0.5f, t.Opacity[btn], ":disabled");
            Assert.True(t.Height[btn].IsAuto, "no longer :enabled");
        });

        Program.Add("cascade: shorthands and initial", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                .a { margin: 1px 2px 3px; border-width: 4px; border-color: red green; border-radius: 1px 2px 3px 4px; flex: 2; }
                .b { -unity-background-scale-mode: scale-and-crop; transition: scale 0.15s ease-out-cubic, background-color 120ms; }
                .c { flex: 1 0 auto; background-position: right 10px bottom; -unity-text-outline: 1px white; }
                .d { margin: initial; flex-shrink: initial; transform-origin: center bottom; translate: -50% 0; scale: 1.04 1.04; rotate: 0.5turn; }
                .e { flex: none; text-shadow: 1px 1px 2px rgba(0, 0, 0, 0.7); background-size: 10px auto; background-repeat: repeat-x; }
                """);
            var (t, root, el) = One(s, "a");
            int m = el * 4;
            Assert.Near(1, t.Margin[m + Edge.Top].Value, "margin top");
            Assert.Near(2, t.Margin[m + Edge.Right].Value, "margin right");
            Assert.Near(3, t.Margin[m + Edge.Bottom].Value, "margin bottom");
            Assert.Near(2, t.Margin[m + Edge.Left].Value, "margin left = right");
            Assert.Near(4, t.Border[m + Edge.Left], "border width");
            Assert.True(t.BorderColor[m + Edge.Top] == new Color4(1, 0, 0, 1) && t.BorderColor[m + Edge.Left] == Color4.FromBytes(0, 128, 0), "border colours");
            Assert.Near(3, t.BorderRadius[m + 2].Value, "bottom-right radius");
            Assert.Near(2, t.Grow[el], "flex grow");
            Assert.Near(1, t.Shrink[el], "flex shrink");
            Assert.True(t.Basis[el].Unit == Unit.Percent && t.Basis[el].Value == 0, "flex: 2 gives basis 0%");

            t.AddClass(el, "b");
            UiStyle.Update(t, root);
            Assert.True(t.BackgroundSize[el].Type == BackgroundSizeType.Cover, "scale-and-crop = cover");
            Assert.True(t.BackgroundRepeatX[el] == Repeat.NoRepeat && t.BackgroundPositionX[el].Keyword == BackgroundPositionKeyword.Center, "centred, no repeat");
            TransitionSet tr = t.Transitions[el];
            Assert.True(tr.PropertyCount == 2 && tr.Properties[0] == (int)StyleProp.Scale && tr.Properties[1] == (int)StyleProp.BackgroundColor, "transition properties");
            Assert.Near(0.12f, tr.Durations[1], "120ms", 1e-5f);
            Assert.True(tr.Easings[0] == (int)Easing.EaseOutCubic, "easing");

            t.AddClass(el, "c");
            UiStyle.Update(t, root);
            Assert.True(t.Basis[el].IsAuto && t.Shrink[el] == 0 && t.Grow[el] == 1, "flex: 1 0 auto");
            Assert.True(t.BackgroundPositionX[el].Keyword == BackgroundPositionKeyword.Right && t.BackgroundPositionX[el].Offset.Value == 10, "right 10px");
            Assert.True(t.BackgroundPositionY[el].Keyword == BackgroundPositionKeyword.Bottom, "bottom");
            Assert.True(t.OutlineWidth[el] == 1 && t.OutlineColor[el] == Color4.White, "text outline");

            t.AddClass(el, "d");
            UiStyle.Update(t, root);
            Assert.Near(0, t.Margin[m + Edge.Top].Value, "margin: initial");
            Assert.Near(1, t.Shrink[el], "flex-shrink: initial");
            Assert.True(t.OriginX[el].Value == 50 && t.OriginY[el].Value == 100, "center bottom");
            Assert.True(t.TranslateX[el].Unit == Unit.Percent && t.TranslateX[el].Value == -50, "translate -50%");
            Assert.Near(1.04f, t.ScaleX[el], "scale");
            Assert.Near(180, t.Rotate[el], "0.5turn");

            t.AddClass(el, "e");
            UiStyle.Update(t, root);
            Assert.True(t.Grow[el] == 0 && t.Shrink[el] == 0, "flex: none");
            Assert.True(t.TextShadow[el].Blur == 2 && Math.Abs(t.TextShadow[el].Color.A - 0.7f) < 1e-5, "text shadow");
            Assert.True(t.BackgroundSize[el].X.Value == 10 && t.BackgroundSize[el].Y.IsAuto, "background-size 10px auto");
            Assert.True(t.BackgroundRepeatX[el] == Repeat.Repeat && t.BackgroundRepeatY[el] == Repeat.NoRepeat, "repeat-x");
        });

        Program.Add("cascade: layout is invalidated only by layout changes", () =>
        {
            UiStyleSheet s = UssParser.Parse(".a { width: 10px; } .a.wide { width: 20px; } .a.red { background-color: red; }");
            var (t, root, el) = One(s, "a");
            UiLayout.Run(t, root, 100, 100, 1);
            Assert.True(!t.Dirty[el] && !t.Dirty[root], "clean after layout");
            t.AddClass(el, "red");
            UiStyle.Update(t, root);
            Assert.True(!t.Dirty[el] && !t.Dirty[root], "a colour change keeps layout");
            Assert.True(t.VisualDirty[el], "but marks the element for drawing");
            t.AddClass(el, "wide");
            UiStyle.Update(t, root);
            Assert.True(t.Dirty[el] && t.Dirty[root], "a width change dirties layout up to the root");
            UiLayout.Run(t, root, 100, 100, 1);
            Assert.Near(20, t.LayoutW[el], "new width laid out");
        });

        Program.Add("cascade: only dirty elements are restyled", () =>
        {
            UiStyleSheet s = UssParser.Parse(".row { flex-direction: row; } .cell { width: 10px; } .cell.on { width: 12px; }");
            var t = new UiTree();
            int root = t.Create();
            t.AddStyleSheet(root, s);
            int target = -1;
            for (int r = 0; r < 10; r++)
            {
                int row = t.Create();
                t.AppendChild(root, row);
                t.AddClass(row, "row");
                for (int c = 0; c < 10; c++)
                {
                    int cell = t.Create();
                    t.AppendChild(row, cell);
                    t.AddClass(cell, "cell");
                    target = cell;
                }
            }

            UiStyle.Update(t, root);
            Assert.True(UiStyle.ScratchOf(t).Restyled == 111, "first pass styles everything");
            UiStyle.Update(t, root);
            Assert.True(UiStyle.ScratchOf(t).Restyled == 0, "nothing dirty");
            t.AddClass(target, "on");
            UiStyle.Update(t, root);
            Assert.True(UiStyle.ScratchOf(t).Restyled == 1, "one class change restyles one element, got " + UiStyle.ScratchOf(t).Restyled);
            Assert.Near(12, t.Width[target].Value, "restyled");
        });

        Program.Add("cascade: speed and allocations (report)", () =>
        {
            UiStyleSheet s = UssParser.Parse("""
                :root { --c-text: rgb(249, 235, 205); --c-card: rgb(47, 59, 51); --r-card: 9px; }
                .list { flex-direction: column; padding: 8px; }
                .row { flex-direction: row; align-items: center; margin-bottom: 4px; background-color: var(--c-card); border-radius: var(--r-card); }
                .row:hover { background-color: rgb(61, 71, 58); }
                .row .icon { width: 24px; height: 24px; flex-shrink: 0; }
                .row .title { flex-grow: 1; color: var(--c-text); font-size: 16px; -unity-font-style: bold; }
                .row .value { color: rgb(218, 204, 174); -unity-text-align: middle-right; }
                .list > .row:hover .title { color: white; }
                """);
            var t = new UiTree(2048);
            int root = t.Create();
            t.AddStyleSheet(root, s);
            t.AddClass(root, "list");
            int firstRow = -1;
            for (int r = 0; r < 250; r++)
            {
                int row = t.Create();
                t.AppendChild(root, row);
                t.AddClass(row, "row");
                firstRow = firstRow < 0 ? row : firstRow;
                foreach (string cls in new[] { "icon", "title", "value" })
                {
                    int e = t.Create();
                    t.AppendChild(row, e);
                    t.AddClass(e, cls);
                }
            }

            UiStyle.Update(t, root);
            const int runs = 50;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < runs; n++)
            {
                t.MarkStyleDirty(root, true);
                UiStyle.Update(t, root);
            }

            double full = sw.Elapsed.TotalMilliseconds * 1000 / runs;
            long before = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            for (int n = 0; n < 1000; n++)
            {
                t.SetPseudoState(firstRow, PseudoState.Hover, (n & 1) == 0);
                UiStyle.Update(t, root);
            }

            double hover = sw.Elapsed.TotalMilliseconds * 1000 / 1000;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine($"  full restyle of {t.AliveCount} elements: {full:F0} us; hover on a row: {hover:F1} us");
            Assert.True(bytes == 0, $"restyle allocated {bytes} bytes");
            Assert.True(t.Color[t.NextSibling[t.FirstChild[firstRow]]] != Color4.Black, "title coloured");
        });

        Program.Add("uss: corpus (USS_DIR, report)", () =>
        {
            string? dir = Environment.GetEnvironmentVariable("USS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            int files = 0, rules = 0, errors = 0, warnings = 0;
            foreach (string f in Directory.EnumerateFiles(dir, "*.uss", SearchOption.AllDirectories))
            {
                UiStyleSheet s = UssParser.Parse(File.ReadAllText(f), f);
                files++;
                rules += s.RuleCount;
                foreach (UssDiagnostic d in s.Diagnostics)
                {
                    if (d.Severity == DiagnosticSeverity.Error)
                    {
                        errors++;
                    }
                    else
                    {
                        warnings++;
                    }

                    if (Environment.GetEnvironmentVariable("USS_VERBOSE") == "1")
                    {
                        Console.WriteLine($"  {Path.GetFileName(f)}:{d}");
                    }
                }
            }

            Console.WriteLine($"  corpus: {files} files, {rules} rules, {errors} errors, {warnings} warnings");
            Assert.True(errors == 0, "the corpus parses without errors");
        });
    }

    private static (UiTree t, int root, int el) One(UiStyleSheet sheet, params string[] classes)
    {
        var t = new UiTree();
        int root = t.Create();
        int el = t.Create();
        t.AppendChild(root, el);
        t.AddStyleSheet(root, sheet);
        foreach (string c in classes)
        {
            t.AddClass(el, c);
        }

        UiStyle.Update(t, root);
        return (t, root, el);
    }

    private static string Diags(UiStyleSheet s) => string.Join("\n", s.Diagnostics);
}
