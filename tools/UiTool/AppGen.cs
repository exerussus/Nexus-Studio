using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.UiTool;

/// <summary>
/// nexus-ui gen: code for the screens of an app, from Assets/App/app.json and the views' layouts.
/// <list type="bullet">
/// <item><c>Views</c>: a property per view with its id (PageId, PopupId, FragmentId) and <c>Connect</c>, which checks the
/// table matches and sets every view's hooks.</item>
/// <item>A static partial class per view (<c>LoginPage</c>, <c>SettingsPopup</c>, <c>HudFragment</c>) with
/// <c>E</c>, the elements of its layout that have a name (found when the layout is built, -1 when missing), and the
/// partial hooks <c>OnInit</c>, <c>OnShow</c>, <c>OnHide</c>: a hook the app does not write costs nothing.</item>
/// <item><c>Signals</c>: the id of every signal button found in the layouts (<c>signal-button</c> class or
/// <c>SignalButton</c>), to compare with <see cref="AppSignal.Id"/>.</item>
/// </list>
/// The file is written only when its text changes, so a build that changed nothing compiles nothing.
/// </summary>
internal static class AppGen
{
    private sealed class View
    {
        public required AppManifest.Entry Entry;
        public required int Slot;
        public required string Class;
        public required string Name;
        public readonly List<(string Name, string Field)> Elements = new();
    }

    public static int Run(string project, string output, string ns)
    {
        string manifestPath = Path.Combine(project, AppManifest.DefaultPath);
        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine(manifestPath + ": not found");
            return 1;
        }

        AppManifest manifest = AppManifest.Parse(File.ReadAllText(manifestPath));
        var errors = new List<string>(manifest.Problems);
        var assets = new UiAssets(new DirectoryAssetSource(project));
        var views = new List<View>();
        signals.Clear();
        foreach (List<AppManifest.Entry> list in new[] { manifest.Pages, manifest.Popups, manifest.Fragments })
        {
            foreach (AppManifest.Entry e in list)
            {
                if (!AppManifest.IsValidId(e.Id) || views.Exists(v => v.Entry.Id == e.Id))
                {
                    continue; // reported by the manifest
                }

                string name = AppManifest.TypeName(e.Id);
                var view = new View { Entry = e, Slot = views.Count, Class = name + e.Kind, Name = name };
                if (views.Exists(v => v.Name == name))
                {
                    errors.Add(AppManifest.DefaultPath + ":" + e.Line + ": \"" + e.Id + "\" gives the name " + name + " another view has");
                }

                string layout = AppManifest.UxmlPath(e.Kind, e.Id);
                if (!File.Exists(Path.Combine(project, layout)))
                {
                    errors.Add(layout + ": no layout for " + e.Kind.ToString().ToLowerInvariant() + " \"" + e.Id + "\" (" + AppManifest.DefaultPath + ":" + e.Line + ")");
                }
                else
                {
                    CollectNames(assets, layout, view, errors, new HashSet<string>(StringComparer.Ordinal), 0);
                }

                views.Add(view);
            }
        }

        // the app's own screens may have signal buttons too
        foreach (AppScreen screen in new[] { AppScreen.Loading, AppScreen.Error, AppScreen.Critical })
        {
            string layout = AppViews.ScreenLayoutPath(screen);
            if (File.Exists(Path.Combine(project, layout)) && assets.LoadUxml(layout) is { } doc)
            {
                CollectSignals(doc);
            }
        }

        var signalFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (string signal in signals)
        {
            if (!signalFields.Add(FieldName(signal)))
            {
                errors.Add("signals: \"" + signal + "\" and another signal give the same name " + FieldName(signal));
            }
        }

        // the sound catalog, when the app has one: a constant per event (its number in the catalog)
        List<string>? soundKeys = null;
        string soundsPath = Path.Combine(project, NexusStudio.AppCore.Audio.SoundCatalog.DefaultPath);
        if (File.Exists(soundsPath))
        {
            var cat = NexusStudio.AppCore.Audio.SoundCatalog.Parse(File.ReadAllText(soundsPath));
            soundKeys = cat.Sounds.ConvertAll(s => s.Key);
            foreach (string problem in cat.Problems)
            {
                // a missing default or an empty event still builds: the catalog is used as far as it goes
                Console.WriteLine("warning: " + NexusStudio.AppCore.Audio.SoundCatalog.DefaultPath + ": " + problem);
            }

            var names = new HashSet<string>();
            foreach (string key in soundKeys)
            {
                if (!names.Add(NexusStudio.AppCore.Audio.SoundCatalog.ConstantName(key)))
                {
                    errors.Add(NexusStudio.AppCore.Audio.SoundCatalog.DefaultPath + ": \"" + key + "\" gives the same constant as another key");
                }
            }
        }

        if (errors.Count > 0)
        {
            foreach (string error in errors)
            {
                Console.Error.WriteLine("error: " + error);
            }

            return 1;
        }

        string code = Generate(views, ns);
        if (soundKeys != null)
        {
            code += SoundsClass(soundKeys);
        }
        string? dir = Path.GetDirectoryName(Path.GetFullPath(output));
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
        }

        if (!File.Exists(output) || File.ReadAllText(output) != code)
        {
            File.WriteAllText(output, code);
            Console.WriteLine("nexus-ui gen: " + views.Count + " views -> " + output);
        }

        return 0;
    }

    /// <summary>Named elements of a layout and of the templates it instantiates; a name used twice is an error.</summary>
    private static void CollectNames(UiAssets assets, string path, View view, List<string> errors, HashSet<string> seenFields, int depth)
    {
        UxmlAsset? doc = assets.LoadUxml(path);
        if (doc == null || depth > 16)
        {
            return;
        }

        foreach (UssDiagnostic d in doc.Diagnostics)
        {
            if (d.Severity == DiagnosticSeverity.Error)
            {
                errors.Add(path + ":" + d.Line + ": " + d.Message);
            }
        }

        CollectSignals(doc);
        foreach ((string name, int line, string? template) in doc.NamedElements())
        {
            if (name.Length > 0)
            {
                string field = FieldName(name);
                if (view.Elements.Exists(x => x.Name == name))
                {
                    errors.Add(path + ":" + line + ": the name \"" + name + "\" is used twice in " + view.Entry.Id + "; names of a view's elements are unique");
                }
                else if (!seenFields.Add(field))
                {
                    errors.Add(path + ":" + line + ": \"" + name + "\" and another name of " + view.Entry.Id + " give the same field " + field);
                }
                else
                {
                    view.Elements.Add((name, field));
                }
            }

            if (template != null)
            {
                CollectNames(assets, template, view, errors, seenFields, depth + 1);
            }
        }
    }

    private static readonly SortedSet<string> signals = new(StringComparer.Ordinal);

    private static void CollectSignals(UxmlAsset doc)
    {
        foreach (string name in doc.NamesWith(AppViews.SignalClass, AppViews.SignalButtonType))
        {
            signals.Add(name);
        }
    }

    /// <summary>An element name as a C# field: playButton → PlayButton, hud-slot → HudSlot.</summary>
    private static string FieldName(string name)
    {
        string type = AppManifest.TypeName(name);
        return type.Length == 0 ? "_" : type;
    }

    private static string SoundsClass(List<string> keys)
    {
        var b = new StringBuilder();
        b.AppendLine();
        b.AppendLine("/// <summary>Sound events of " + NexusStudio.AppCore.Audio.SoundCatalog.DefaultPath + ": AppAudio.Play(Sounds.X).</summary>");
        b.AppendLine("public static class Sounds");
        b.AppendLine("{");
        for (int i = 0; i < keys.Count; i++)
        {
            b.Append("    /// <summary>").Append(keys[i]).AppendLine("</summary>");
            b.Append("    public const int ").Append(NexusStudio.AppCore.Audio.SoundCatalog.ConstantName(keys[i])).Append(" = ").Append(i).AppendLine(";");
        }

        b.AppendLine("}");
        return b.ToString();
    }

    private static string Generate(List<View> views, string ns)
    {
        var b = new StringBuilder();
        b.AppendLine("// <auto-generated>");
        b.AppendLine("// nexus-ui gen, from " + AppManifest.DefaultPath + " and the views' layouts. Do not edit: it is written again on build.");
        b.AppendLine("// </auto-generated>");
        b.AppendLine("#nullable enable");
        b.AppendLine("using NexusStudio.AppCore.Ui;");
        b.AppendLine("using NexusStudio.AppCore.Views;");
        b.AppendLine();
        b.AppendLine("namespace " + ns + ";");
        b.AppendLine();
        b.AppendLine("/// <summary>Views of the app, in the order of app.json (slots of <see cref=\"AppViews\"/>).</summary>");
        b.AppendLine("public static class Views");
        b.AppendLine("{");
        foreach (View v in views)
        {
            b.Append("    public static ").Append(IdType(v)).Append(' ').Append(v.Name).Append(" => new(").Append(v.Slot).AppendLine(");");
        }

        b.AppendLine();
        b.AppendLine("    /// <summary>Checks the table was built from the same app.json and sets every view's hooks.</summary>");
        b.AppendLine("    public static unsafe void Connect(AppViews views)");
        b.AppendLine("    {");
        b.Append("        if (views.Count != ").Append(views.Count);
        foreach (View v in views)
        {
            b.Append(" || views.Ids[").Append(v.Slot).Append("] != \"").Append(v.Entry.Id).Append('"');
        }

        b.AppendLine(")");
        b.AppendLine("        {");
        b.AppendLine("            throw new System.InvalidOperationException(\"The views do not match the generated code: app.json changed after the build.\");");
        b.AppendLine("        }");
        b.AppendLine();
        foreach (View v in views)
        {
            string cls = "global::" + ns + "." + v.Class;
            b.Append("        ").Append(cls).AppendLine(".E = new(); // a table built again (a restart) has no elements yet");
            b.Append("        views.SetHooks(").Append(v.Name).Append(", new ViewHooks { OnInit = &").Append(cls).Append(".__Init, OnShow = &")
                .Append(cls).Append(".__Show, OnHide = &").Append(cls).AppendLine(".__Hide });");
        }

        b.AppendLine("    }");
        b.AppendLine("}");
        if (signals.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("/// <summary>Signal buttons of the layouts: compare with <see cref=\"AppSignal.Id\"/>.</summary>");
            b.AppendLine("public static class Signals");
            b.AppendLine("{");
            foreach (string signal in signals)
            {
                b.Append("    public static readonly int ").Append(FieldName(signal)).Append(" = UiNames.Intern(\"").Append(signal).AppendLine("\");");
            }

            b.AppendLine("}");
        }

        foreach (View v in views)
        {
            b.AppendLine();
            b.Append("/// <summary>The ").Append(v.Entry.Kind.ToString().ToLowerInvariant()).Append(" \"").Append(v.Entry.Id).Append("\" (")
                .Append(AppManifest.UxmlPath(v.Entry.Kind, v.Entry.Id)).AppendLine(").</summary>");
            b.Append("public static partial class ").AppendLine(v.Class);
            b.AppendLine("{");
            b.Append("    public static ").Append(IdType(v)).Append(" Id => new(").Append(v.Slot).AppendLine(");");
            b.AppendLine();
            b.AppendLine("    /// <summary>Named elements of the layout: element indices in the tree, -1 when missing. Set when the layout is built.</summary>");
            b.AppendLine("    public static Elements E = new();");
            b.AppendLine();
            b.AppendLine("    /// <summary>Once, after the layout is built and <see cref=\"E\"/> is set.</summary>");
            b.AppendLine("    static partial void OnInit(AppViews views);");
            b.AppendLine("    /// <summary>The view became visible.</summary>");
            b.AppendLine("    static partial void OnShow(AppViews views);");
            b.AppendLine("    /// <summary>The view stops being visible.</summary>");
            b.AppendLine("    static partial void OnHide(AppViews views);");
            b.AppendLine();
            b.AppendLine("    internal static void __Init(AppViews views)");
            b.AppendLine("    {");
            b.Append("        E.Bind(views.Tree, views.RootOf[").Append(v.Slot).AppendLine("]);");
            b.AppendLine("        OnInit(views);");
            b.AppendLine("    }");
            b.AppendLine();
            b.AppendLine("    internal static void __Show(AppViews views) => OnShow(views);");
            b.AppendLine();
            b.AppendLine("    internal static void __Hide(AppViews views) => OnHide(views);");
            b.AppendLine();
            b.AppendLine("    public struct Elements");
            b.AppendLine("    {");
            foreach ((string name, string field) in v.Elements)
            {
                b.Append("        public int ").Append(field).AppendLine(" = -1;");
            }

            b.AppendLine();
            b.AppendLine("        public Elements()");
            b.AppendLine("        {");
            b.AppendLine("        }");
            b.AppendLine();

            foreach ((string name, string field) in v.Elements)
            {
                b.Append("        private static readonly int N").Append(field).Append(" = UiNames.Intern(\"").Append(name).AppendLine("\");");
            }

            if (v.Elements.Count > 0)
            {
                b.AppendLine();
            }

            b.AppendLine("        public void Bind(UiTree tree, int root)");
            b.AppendLine("        {");
            foreach ((string name, string field) in v.Elements)
            {
                b.Append("            ").Append(field).Append(" = tree.FindByName(root, N").Append(field).AppendLine(");");
            }

            b.AppendLine("        }");
            b.AppendLine("    }");
            b.AppendLine("}");
        }

        return b.ToString().Replace("\r\n", "\n");
    }

    private static string IdType(View v) => v.Entry.Kind switch
    {
        ViewKind.Page => "PageId",
        ViewKind.Popup => "PopupId",
        _ => "FragmentId",
    };
}
