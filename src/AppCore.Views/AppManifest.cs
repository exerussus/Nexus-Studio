using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace NexusStudio.AppCore.Views;

/// <summary>
/// The screens of an app as <c>Assets/App/app.json</c> describes them. Layout files are found by convention,
/// <c>Assets/App/Pages|Popups|Fragments/&lt;Type&gt;/&lt;id&gt;.uxml</c>, so the file holds only what cannot be
/// derived: the order of pages (the first is the start page), what «back» does, and where fragments are shown.
/// <code>
/// {
///   "pages":     [ "login", { "id": "world", "back": "none", "cursor": "lock" }, { "id": "shop", "back": "page:world" } ],
///   "popups":    [ "settings" ],
///   "fragments": [ { "id": "hud", "in": "page:world", "host": "hud-slot" } ]
/// }
/// </code>
/// A fragment without "host" goes to the owner's only fragment host. An optional "ui" object says how the layouts are
/// shown (see <see cref="UiSettings"/>): the theme, the reference width, and the element types of another runtime the
/// layouts use (layers, fragment hosts, stand-ins).
/// </summary>
public sealed class AppManifest
{
    public const string DefaultPath = "Assets/App/app.json";

    public sealed class Entry
    {
        public required string Id;
        public required ViewKind Kind;
        public PageBack Back;
        /// <summary>Page id for <see cref="PageBack.ToPage"/>.</summary>
        public string? BackTarget;
        public PageCursor Cursor;
        public ViewKind OwnerKind;
        /// <summary>Id of the page or popup a fragment is shown in.</summary>
        public string? Owner;
        /// <summary>host-id of the fragment host in the owner's layout; null = its only host.</summary>
        public string? Host;
        /// <summary>Line in app.json, for messages.</summary>
        public int Line;
    }

    /// <summary>How the layouts are shown; every field is optional.</summary>
    public sealed class UiSettings
    {
        /// <summary>Project path of the theme (.tss); null = the engine's built-in theme.</summary>
        public string? Theme;
        /// <summary>Layout units across the screen ("scale with screen size, match width"); 0 = the runner's default.</summary>
        public float ReferenceWidth;
        /// <summary>
        /// Blend in linear light, as a Unity project in the Linear colour space draws ("colorSpace": "linear"); false =
        /// gamma, the default.
        /// </summary>
        public bool Linear;
        /// <summary>Type name of the root element, for themes that select it (UI Toolkit: UIDocumentRootElement).</summary>
        public string? RootType;
        /// <summary>Full type names of layer elements: full-screen ones and those inside the safe area.</summary>
        public readonly List<string> Layers = new();
        public readonly List<string> SafeLayers = new();
        /// <summary>Full type names of fragment hosts of another runtime.</summary>
        public readonly List<string> HostTypes = new();
        /// <summary>Stand-ins for custom elements: "Full.Type.Name=class1,class2[/labelClass]".</summary>
        public readonly List<string> Elements = new();

        /// <summary>The element registry these settings ask for: the default one plus the layers and stand-ins.</summary>
        public NexusStudio.AppCore.Ui.UiElementRegistry MakeRegistry()
        {
            var registry = NexusStudio.AppCore.Ui.UiElementRegistry.CreateDefault();
            foreach (string type in Layers)
            {
                registry.Register(type, NexusStudio.AppCore.Ui.UiElementRegistry.Layer(false));
            }

            foreach (string type in SafeLayers)
            {
                registry.Register(type, NexusStudio.AppCore.Ui.UiElementRegistry.Layer(true));
            }

            foreach (string spec in Elements)
            {
                registry.RegisterStandIn(spec);
            }

            return registry;
        }
    }

    public readonly UiSettings Ui = new();
    public readonly List<Entry> Pages = new();
    public readonly List<Entry> Popups = new();
    public readonly List<Entry> Fragments = new();
    public readonly List<string> Problems = new();
    public string Path { get; private set; } = DefaultPath;

    public static AppManifest Parse(string json, string path = DefaultPath)
    {
        var m = new AppManifest { Path = path };
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        try
        {
            m.ReadRoot(ref reader, bytes);
        }
        catch (JsonException e)
        {
            m.Problems.Add(path + ": " + e.Message);
        }

        m.Check();
        return m;
    }

    /// <summary>Type name of an id, as in folder and class names: game_over → GameOver.</summary>
    public static string TypeName(string id)
    {
        var sb = new StringBuilder(id.Length);
        bool up = true;
        foreach (char c in id)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(up ? char.ToUpperInvariant(c) : c);
                up = false;
            }
            else
            {
                up = true;
            }
        }

        if (sb.Length > 0 && char.IsAsciiDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    /// <summary>Project path of a view's layout by convention.</summary>
    public static string UxmlPath(ViewKind kind, string id)
    {
        string folder = kind switch
        {
            ViewKind.Page => "Pages",
            ViewKind.Popup => "Popups",
            _ => "Fragments",
        };
        return "Assets/App/" + folder + "/" + TypeName(id) + "/" + id + ".uxml";
    }

    public static bool IsValidId(string id)
    {
        if (id.Length == 0)
        {
            return false;
        }

        foreach (char c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------ reading

    private void ReadRoot(ref Utf8JsonReader r, byte[] bytes)
    {
        Expect(ref r, JsonTokenType.StartObject, "the file is an object");
        while (Next(ref r) == JsonTokenType.PropertyName)
        {
            string key = r.GetString()!;
            switch (key)
            {
                case "pages":
                    ReadList(ref r, bytes, ViewKind.Page, Pages);
                    break;
                case "popups":
                    ReadList(ref r, bytes, ViewKind.Popup, Popups);
                    break;
                case "fragments":
                    ReadList(ref r, bytes, ViewKind.Fragment, Fragments);
                    break;
                case "ui":
                    ReadUi(ref r, bytes);
                    break;
                default:
                    Problem(bytes, r.TokenStartIndex, "unknown key \"" + key + "\"");
                    r.Skip();
                    break;
            }
        }
    }

    private void ReadList(ref Utf8JsonReader r, byte[] bytes, ViewKind kind, List<Entry> list)
    {
        Expect(ref r, JsonTokenType.StartArray, "a list of views");
        while (Next(ref r) != JsonTokenType.EndArray)
        {
            int line = LineOf(bytes, r.TokenStartIndex);
            if (r.TokenType == JsonTokenType.String)
            {
                list.Add(new Entry { Id = r.GetString()!, Kind = kind, Line = line });
                continue;
            }

            if (r.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("line " + line + ": a view is an id or an object");
            }

            var e = new Entry { Id = "", Kind = kind, Line = line };
            while (Next(ref r) == JsonTokenType.PropertyName)
            {
                string key = r.GetString()!;
                Next(ref r);
                string? value = r.TokenType == JsonTokenType.String ? r.GetString() : null;
                switch (key)
                {
                    case "id":
                        e.Id = value ?? "";
                        break;
                    case "back" when kind == ViewKind.Page && value != null:
                        ReadBack(e, value, bytes, r.TokenStartIndex);
                        break;
                    case "cursor" when kind == ViewKind.Page && value != null:
                        switch (value)
                        {
                            case "keep": e.Cursor = PageCursor.Keep; break;
                            case "lock": e.Cursor = PageCursor.Lock; break;
                            case "unlock": e.Cursor = PageCursor.Unlock; break;
                            default: Problem(bytes, r.TokenStartIndex, "cursor is \"keep\", \"lock\" or \"unlock\", not \"" + value + "\""); break;
                        }

                        break;
                    case "in" when kind == ViewKind.Fragment && value != null:
                        ReadOwner(e, value, bytes, r.TokenStartIndex);
                        break;
                    case "host" when kind == ViewKind.Fragment && value != null:
                        e.Host = value;
                        break;
                    default:
                        Problem(bytes, r.TokenStartIndex, "unknown or misplaced \"" + key + "\" in " + kind.ToString().ToLowerInvariant() + " " + e.Id);
                        r.Skip();
                        break;
                }
            }

            list.Add(e);
        }
    }

    private void ReadUi(ref Utf8JsonReader r, byte[] bytes)
    {
        Expect(ref r, JsonTokenType.StartObject, "\"ui\" is an object");
        while (Next(ref r) == JsonTokenType.PropertyName)
        {
            string key = r.GetString()!;
            long at = r.TokenStartIndex;
            Next(ref r);
            switch (key)
            {
                case "theme" when r.TokenType == JsonTokenType.String:
                    Ui.Theme = r.GetString();
                    break;
                case "rootType" when r.TokenType == JsonTokenType.String:
                    Ui.RootType = r.GetString();
                    break;
                case "colorSpace" when r.TokenType == JsonTokenType.String && r.GetString() is "linear" or "gamma":
                    Ui.Linear = r.GetString() == "linear";
                    break;
                case "referenceWidth" when r.TokenType == JsonTokenType.Number:
                    Ui.ReferenceWidth = r.GetSingle();
                    break;
                case "layers" when r.TokenType == JsonTokenType.StartArray:
                    ReadStrings(ref r, Ui.Layers);
                    break;
                case "safeLayers" when r.TokenType == JsonTokenType.StartArray:
                    ReadStrings(ref r, Ui.SafeLayers);
                    break;
                case "hostTypes" when r.TokenType == JsonTokenType.StartArray:
                    ReadStrings(ref r, Ui.HostTypes);
                    break;
                case "elements" when r.TokenType == JsonTokenType.StartArray:
                    ReadStrings(ref r, Ui.Elements);
                    break;
                default:
                    Problem(bytes, at, "unknown key or wrong value \"" + key + "\" in \"ui\"");
                    r.Skip();
                    break;
            }
        }
    }

    private static void ReadStrings(ref Utf8JsonReader r, List<string> into)
    {
        while (Next(ref r) != JsonTokenType.EndArray)
        {
            if (r.TokenType != JsonTokenType.String)
            {
                throw new JsonException("expected a list of strings");
            }

            into.Add(r.GetString()!);
        }
    }

    private void ReadBack(Entry e, string value, byte[] bytes, long at)
    {
        if (value == "previous")
        {
            e.Back = PageBack.Previous;
        }
        else if (value == "none")
        {
            e.Back = PageBack.None;
        }
        else if (value.StartsWith("page:", StringComparison.Ordinal))
        {
            e.Back = PageBack.ToPage;
            e.BackTarget = value.Substring(5);
        }
        else
        {
            Problem(bytes, at, "back is \"previous\", \"none\" or \"page:<id>\", not \"" + value + "\"");
        }
    }

    private void ReadOwner(Entry e, string value, byte[] bytes, long at)
    {
        if (value.StartsWith("page:", StringComparison.Ordinal))
        {
            e.OwnerKind = ViewKind.Page;
            e.Owner = value.Substring(5);
        }
        else if (value.StartsWith("popup:", StringComparison.Ordinal))
        {
            e.OwnerKind = ViewKind.Popup;
            e.Owner = value.Substring(6);
        }
        else
        {
            Problem(bytes, at, "\"in\" is \"page:<id>\" or \"popup:<id>\", not \"" + value + "\"");
        }
    }

    // ------------------------------------------------------------------ checks

    private void Check()
    {
        var seen = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (List<Entry> list in new[] { Pages, Popups, Fragments })
        {
            foreach (Entry e in list)
            {
                string what = e.Kind.ToString().ToLowerInvariant() + " \"" + e.Id + "\"";
                if (!IsValidId(e.Id))
                {
                    Problems.Add(Path + ":" + e.Line + ": " + what + ": an id is Latin letters, digits, '_' and '-'");
                    continue;
                }

                if (seen.TryGetValue(e.Id, out Entry? other))
                {
                    Problems.Add(Path + ":" + e.Line + ": " + what + ": the id is taken by line " + other.Line);
                    continue;
                }

                seen[e.Id] = e;
            }
        }

        foreach (Entry e in Pages)
        {
            if (e.Back == PageBack.ToPage && !Pages.Exists(p => p.Id == e.BackTarget))
            {
                Problems.Add(Path + ":" + e.Line + ": page \"" + e.Id + "\": back goes to an unknown page \"" + e.BackTarget + "\"");
            }
        }

        foreach (Entry e in Fragments)
        {
            List<Entry> owners = e.OwnerKind == ViewKind.Popup ? Popups : Pages;
            if (e.Owner == null)
            {
                Problems.Add(Path + ":" + e.Line + ": fragment \"" + e.Id + "\": \"in\" is missing");
            }
            else if (!owners.Exists(o => o.Id == e.Owner))
            {
                Problems.Add(Path + ":" + e.Line + ": fragment \"" + e.Id + "\": unknown " + e.OwnerKind.ToString().ToLowerInvariant() + " \"" + e.Owner + "\"");
            }
        }

        if (Pages.Count == 0)
        {
            Problems.Add(Path + ": no pages (the first page is where the app starts)");
        }
    }

    // ------------------------------------------------------------------ helpers

    private static JsonTokenType Next(ref Utf8JsonReader r)
    {
        if (!r.Read())
        {
            throw new JsonException("unexpected end of file");
        }

        return r.TokenType;
    }

    private static void Expect(ref Utf8JsonReader r, JsonTokenType type, string what)
    {
        if (Next(ref r) != type)
        {
            throw new JsonException("expected " + what);
        }
    }

    private void Problem(byte[] bytes, long at, string message) => Problems.Add(Path + ":" + LineOf(bytes, at) + ": " + message);

    private static int LineOf(byte[] bytes, long at)
    {
        int line = 1;
        for (long i = 0; i < at && i < bytes.Length; i++)
        {
            if (bytes[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }
}
