using System;
using System.Collections.Generic;
using System.IO;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>UXML compilation, instantiation with styles and templates, and the binary pack.</summary>
internal static class UxmlTests
{
    private const string Menu = """
        <ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:my="Game.Ui" editor-extension-mode="False">
            <Style src="project://database/Assets/Ui/Styles/Common.uss?fileID=7433441132597879392&amp;guid=b8&amp;type=3#Common" />
            <Style src="Menu.uss" />
            <ui:Template name="Card" src="/Assets/Ui/Card.uxml" />
            <!-- a comment -->
            <ui:VisualElement name="panel" class="panel  wide" picking-mode="Ignore">
                <ui:Label text="Hello &amp; welcome" class="title" />
                <ui:Button name="play" text="Play" class="btn btn--primary" />
                <ui:Instance template="Card" class="card-slot" />
                <my:Gauge value="3" />
            </ui:VisualElement>
            <ui:VisualElement name="footer" style="height: 40px; display: none;">
                <Style src="../Ui/Footer.uss" />
            </ui:VisualElement>
        </ui:UXML>
        """;

    private static MemoryAssetSource Source() => new MemoryAssetSource()
        .Add("Assets/Ui/Menu.uxml", Menu)
        .Add("Assets/Ui/Styles/Common.uss", ":root { --accent: rgb(200, 100, 50); } .btn { height: 30px; }")
        .Add("Assets/Ui/Menu.uss", ".panel { flex-direction: row; } .btn--primary { background-color: var(--accent); } .title { font-size: 20px; }")
        .Add("Assets/Ui/Footer.uss", "#footer { width: 100px; }")
        .Add("Assets/Ui/Card.uxml", """
            <ui:UXML xmlns:ui="UnityEngine.UIElements">
                <Style src="Card.uss" />
                <ui:VisualElement name="card" class="card"><ui:Label name="cardTitle" text="Card" /></ui:VisualElement>
            </ui:UXML>
            """)
        .Add("Assets/Ui/Card.uss", ".card { width: 64px; height: 64px; } .card-slot .card { width: 70px; }");

    public static void Register()
    {
        Program.Add("ui from code: build, find, show, clear (as UI Toolkit code does)", () =>
        {
            var t = new UiTree(64);
            int root = t.Create();
            int panel = UiBuild.Box(t, root, "menu-panel bf-card");
            int title = UiBuild.Label(t, panel, "Title", "menu-title");
            int play = UiBuild.Button(t, panel, "Play", "menu-option bf-play");
            int list = UiBuild.ScrollView(t, panel, UiScrollMode.Vertical, out int content, "replays");
            int row = UiBuild.Label(t, list, "a replay", "menu-option");
            Assert.True(t.HasClass(panel, "menu-panel") && t.HasClass(panel, "bf-card") && UiNames.Get(t.TypeName[panel]) == "VisualElement", "box: type and classes");
            Assert.True(UiNames.Get(t.TypeName[title]) == "Label" && t.HasClass(title, "unity-label") && t.TextOf(title).SequenceEqual("Title"), "label");
            Assert.True(UiNames.Get(t.TypeName[play]) == "Button" && t.HasClass(play, "unity-button") && (t.Interact[play] & UiInteract.Clickable) != 0, "button");
            Assert.True(t.Parent[row] == content && UiBuild.ContentOf(t, list) == content, "a ScrollView keeps children in its content");
            Assert.True(UiBuild.Find(t, root, "bf-play") == play && UiBuild.Find(t, panel, "menu-panel") == panel && UiBuild.Find(t, root, "nothing") == -1, "find by class, the root included");
            Assert.True(UiBuild.FindType(t, root, "Label") == title && UiBuild.FindType(t, root, "UnityEngine.UIElements.Button") == play, "find by type, local or full name");
            var all = new List<int>();
            UiBuild.FindAll(t, root, "menu-option", all);
            Assert.True(all.Count == 2 && all[0] == play && all[1] == row, "all with a class, in document order");
            int volume = UiControls.CreateSlider(t, null, 0, 100, 50);
            Assert.True(t.HasClass(volume, "unity-base-field--no-label"), "a slider without a label");
            UiControls.SetFieldLabel(t, volume, "Master, 50%");
            int label = t.FirstChild[volume];
            Assert.True(t.HasClass(label, "unity-slider__label") && t.TextOf(label).SequenceEqual("Master, 50%") && !t.HasClass(volume, "unity-base-field--no-label"), "label made first");
            UiControls.SetFieldLabel(t, volume, "Master, 60%");
            Assert.True(t.FirstChild[volume] == label && t.TextOf(label).SequenceEqual("Master, 60%"), "label text changed in place");
            UiBuild.Show(t, panel, false);
            Assert.True(t.Collapsed[panel], "hidden: display none");
            UiBuild.Clear(t, list);
            Assert.True(!t.Alive[row] && t.FirstChild[content] < 0 && t.Alive[list], "clear empties the content, the view stays");
        });

        Program.Add("ui from code: element.style and style.display over the sheets", () =>
        {
            var t = new UiTree(16);
            int root = t.Create();
            t.AddStyleSheet(root, UssParser.Parse(".hidden { display: none; width: 10px; } .box { width: 50px; }"));
            int a = UiBuild.Box(t, root, "hidden");
            int b = UiBuild.Box(t, root, "box");
            t.SetInlineStyle(b, UssParser.ParseInline("width: 70px; height: 5px;"));
            UiStyle.Update(t, root);
            Assert.True(t.Display[a] == Display.None, "the sheet hides it");
            UiBuild.Show(t, a, true);
            UiStyle.Update(t, root);
            Assert.True(t.Display[a] == Display.Flex, "style.display = flex beats the sheet");
            UiBuild.Show(t, a, false);
            UiStyle.Update(t, root);
            Assert.True(t.Display[a] == Display.None && t.Collapsed[a], "and none hides it again");
            t.SetStyle(b, "width", "120px");
            t.SetStyle(b, "left", "3px");
            UiStyle.Update(t, root);
            Assert.True(t.Width[b].Value == 120 && t.Height[b].Value == 5 && t.Inset[b * 4].Value == 3, "code beats inline, inline stays for the rest: " + t.CodeStyleOf(b));
            t.SetStyle(b, "width", null);
            UiStyle.Update(t, root);
            Assert.True(t.Width[b].Value == 70 && t.CodeStyleOf(b) == "left: 3px;", "a property taken away: back to the inline style");
        });

        Program.Add("uxml: compile", () =>
        {
            UxmlAsset a = UxmlCompiler.Compile(Menu, "Assets/Ui/Menu.uxml");
            Assert.True(a.Diagnostics.Count == 0, string.Join("\n", a.Diagnostics));
            Assert.True(a.NodeCount == 6, "six elements, got " + a.NodeCount);
            var deps = new List<string>(a.Dependencies());
            Assert.True(deps.Contains("Assets/Ui/Styles/Common.uss"), "project:// path resolved: " + string.Join(", ", deps));
            Assert.True(deps.Contains("Assets/Ui/Menu.uss"), "relative path resolved");
            Assert.True(deps.Contains("Assets/Ui/Footer.uss"), "../ resolved");
            Assert.True(deps.Contains("Assets/Ui/Card.uxml"), "template path");
        });

        Program.Add("uxml: malformed documents give diagnostics", () =>
        {
            UxmlAsset a = UxmlCompiler.Compile("<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n  <ui:Label text=\"x\">\n</ui:UXML>", "a.uxml");
            Assert.True(a.HasErrors && a.Diagnostics[0].Line == 3, "mismatched tag on line 3: " + string.Join("\n", a.Diagnostics));
            UxmlAsset b = UxmlCompiler.Compile("<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Instance template=\"Nope\" /></ui:UXML>", "b.uxml");
            Assert.True(b.HasErrors, "unknown template");
            UxmlAsset c = UxmlCompiler.Compile("<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label style=\"width: 5qq\" /></ui:UXML>", "c.uxml");
            Assert.True(c.HasErrors && c.Diagnostics[0].Message.StartsWith("style:"), "bad inline style");
        });

        Program.Add("uxml: clone with styles and templates", () =>
        {
            var assets = new UiAssets(Source());
            var (t, root, warnings) = Clone(assets);
            Assert.True(warnings.Count == 1 && warnings[0].Contains("Game.Ui.Gauge"), "one warning for the unknown type: " + string.Join("\n", warnings));

            int panel = t.FindByName(root, "panel");
            int play = t.FindByName(root, "play");
            int footer = t.FindByName(root, "footer");
            int card = t.FindByName(root, "card");
            int cardTitle = t.FindByName(root, "cardTitle");
            Assert.True(panel >= 0 && play >= 0 && footer >= 0 && card >= 0 && cardTitle >= 0, "named elements exist");
            Assert.True(t.Parent[panel] == root, "top-level elements go under the target");
            Assert.True(t.StyleSheetsOf(root).Length == 2, "top-level <Style> sheets are attached to the target");
            Assert.True(t.StyleSheetsOf(footer).Length == 1, "nested <Style> attaches to its element");
            Assert.True(UiNames.Get(t.TypeName[play]) == "Button", "type name");
            Assert.True(t.HasClass(play, "unity-button") && t.HasClass(play, "btn--primary"), "built-in and own classes");
            Assert.True(t.Text[play] == "Play" && t.Text[t.FirstChild[panel]] == "Hello & welcome", "text with entities");
            Assert.True(t.Picking[panel] == PickingMode.Ignore, "picking-mode");

            int slot = t.Parent[card];
            Assert.True(UiNames.Get(t.TypeName[slot]) == "TemplateContainer" && t.HasClass(slot, "card-slot"), "instance is a TemplateContainer with its classes");
            Assert.True(t.StyleSheetsOf(slot).Length == 1, "template sheets attach to the container");

            Assert.True(t.Direction[panel] == FlexDirection.Row, "Menu.uss applies");
            Assert.True(t.BackgroundColor[play] == Color4.FromBytes(200, 100, 50), "variable from Common.uss :root");
            Assert.Near(30, t.Height[play].Value, "Common.uss applies");
            Assert.Near(20, t.FontSize[t.FirstChild[panel]], "label font size");
            Assert.Near(70, t.Width[card].Value, "template rule with an outer class");
            Assert.True(t.Display[footer] == Display.None && t.Height[footer].Value == 40, "inline style");
            Assert.Near(100, t.Width[footer].Value, "nested sheet");
        });

        Program.Add("uxml: pack round trip", () =>
        {
            var compiled = new UiAssets(Source());
            Clone(compiled);
            var stream = new MemoryStream();
            UiPack.Write(stream, compiled.Sheets, compiled.Documents);
            stream.Position = 0;
            var shipped = new UiAssets();
            UiPack.Read(stream, shipped);

            var (t1, r1, _) = Clone(compiled);
            var (t2, r2, w2) = Clone(shipped);
            Assert.True(shipped.Problems.Count == 0, "everything came from the pack: " + string.Join("\n", shipped.Problems));
            Assert.True(t1.AliveCount == t2.AliveCount, "same element count");
            UiLayout.Run(t1, r1, 400, 300, 1);
            UiLayout.Run(t2, r2, 400, 300, 1);
            for (int i = 0; i < t1.Count; i++)
            {
                Assert.True(t1.RectX[i] == t2.RectX[i] && t1.RectY[i] == t2.RectY[i] && t1.RectW[i] == t2.RectW[i] && t1.RectH[i] == t2.RectH[i],
                    "same layout for element " + i);
                Assert.True(t1.BackgroundColor[i] == t2.BackgroundColor[i] && t1.TypeName[i] == t2.TypeName[i] && t1.Text[i] == t2.Text[i], "same style " + i);
            }

            Console.WriteLine($"  pack: {stream.Length} bytes for {new List<UiStyleSheet>(compiled.Sheets).Count} sheets and {new List<UxmlAsset>(compiled.Documents).Count} documents");
        });

        Program.Add("uxml: pilot screens (PILOT_DIR, report)", () =>
        {
            string? dir = Environment.GetEnvironmentVariable("PILOT_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(Path.Combine(dir, "Assets")))
            {
                return;
            }

            var assets = new UiAssets(new DirectoryAssetSource(dir));
            var registry = UiElementRegistry.CreateDefault();
            int docs = 0, elements = 0, errors = 0;
            var unknown = new SortedSet<string>();
            var missing = new SortedSet<string>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (string f in Directory.EnumerateFiles(Path.Combine(dir, "Assets"), "*.uxml", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(dir, f).Replace('\\', '/');
                UxmlAsset? a = assets.LoadUxml(path);
                if (a == null)
                {
                    continue;
                }

                docs++;
                foreach (UssDiagnostic d in a.Diagnostics)
                {
                    if (d.Severity == DiagnosticSeverity.Error)
                    {
                        errors++;
                        Console.WriteLine($"  {path}:{d}");
                    }
                }

                var t = new UiTree(512);
                int root = t.Create();
                var warnings = new List<string>();
                Uxml.CloneTree(t, root, a, assets, registry, warnings);
                foreach (string w in warnings)
                {
                    int at = w.IndexOf("unknown element type ", StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        unknown.Add(w.Substring(at + 21).Split(';')[0]);
                    }
                    else
                    {
                        missing.Add(w);
                    }
                }

                UiStyle.Update(t, root);
                UiLayout.Run(t, root, 1080, 1920, 1);
                elements += t.AliveCount;
            }

            Console.WriteLine($"  pilot: {docs} documents, {elements} elements, {errors} errors, {sw.ElapsedMilliseconds} ms (cold, with parsing)");
            Console.WriteLine("  project element types to register: " + string.Join(", ", unknown));
            foreach (string m in missing)
            {
                Console.WriteLine("  " + m);
            }

            foreach (string p in assets.Problems)
            {
                Console.WriteLine("  " + p);
            }

            Assert.True(errors == 0, "pilot documents compile without errors");

            // The same screens from a pack must come out identical.
            var stream = new MemoryStream();
            UiPack.Write(stream, assets.Sheets, assets.Documents);
            stream.Position = 0;
            var shipped = new UiAssets();
            sw.Restart();
            UiPack.Read(stream, shipped);
            long readMs = sw.ElapsedMilliseconds;
            foreach (UxmlAsset doc in new List<UxmlAsset>(assets.Documents))
            {
                var t1 = new UiTree(512);
                var t2 = new UiTree(512);
                int r1 = t1.Create(), r2 = t2.Create();
                Uxml.CloneTree(t1, r1, doc, assets, registry);
                Uxml.CloneTree(t2, r2, shipped.LoadUxml(doc.Path)!, shipped, registry);
                UiStyle.Update(t1, r1);
                UiStyle.Update(t2, r2);
                UiLayout.Run(t1, r1, 1080, 1920, 1);
                UiLayout.Run(t2, r2, 1080, 1920, 1);
                Assert.True(t1.AliveCount == t2.AliveCount, doc.Path + ": element count");
                for (int i = 0; i < t1.Count; i++)
                {
                    bool same = t1.RectX[i] == t2.RectX[i] && t1.RectY[i] == t2.RectY[i] && t1.RectW[i] == t2.RectW[i] && t1.RectH[i] == t2.RectH[i] &&
                                t1.BackgroundColor[i] == t2.BackgroundColor[i] && t1.Color[i] == t2.Color[i] && t1.BackgroundImage[i] == t2.BackgroundImage[i] &&
                                t1.BorderRadius[i * 4].Value == t2.BorderRadius[i * 4].Value && t1.Transitions[i].Equals(t2.Transitions[i]) &&
                                t1.Opacity[i] == t2.Opacity[i] && t1.FontStyle[i] == t2.FontStyle[i];
                    Assert.True(same, doc.Path + ": element " + i + " differs after the pack");
                }
            }

            Console.WriteLine($"  pilot pack: {stream.Length} bytes, read in {readMs} ms; every screen identical to the text version");
        });
    }

    private static (UiTree t, int root, List<string> warnings) Clone(UiAssets assets)
    {
        var t = new UiTree();
        int root = t.Create();
        var warnings = new List<string>();
        UxmlAsset doc = assets.LoadUxml("Assets/Ui/Menu.uxml")!;
        Uxml.CloneTree(t, root, doc, assets, UiElementRegistry.CreateDefault(), warnings);
        UiStyle.Update(t, root);
        return (t, root, warnings);
    }
}
