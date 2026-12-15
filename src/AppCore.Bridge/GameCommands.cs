using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime;
using System.Text;
using System.Text.Json.Nodes;
using NexusStudio.AppCore;
using NexusStudio.AppCore.App;
using NexusStudio.AppCore.Commands;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.Bridge;

/// <summary>The last lines the game logged (<see cref="NxUtil.Log"/>), numbered, for <c>game.logs</c>.</summary>
public static class GameLog
{
    private const int Capacity = 2000;
    private static readonly string[] Lines = new string[Capacity];
    private static readonly double[] Times = new double[Capacity];
    private static long next;

    public static long Next => next;

    internal static void Start()
    {
        Action<string>? before = NxUtil.Listener;
        NxUtil.Listener = line =>
        {
            before?.Invoke(line);
            Lines[next % Capacity] = line;
            Times[next % Capacity] = AppFrame.Now;
            next++;
        };
    }

    public static IEnumerable<(long Seq, double Time, string Text)> Since(long seq)
    {
        for (long i = Math.Max(seq, Math.Max(0, next - Capacity)); i < next; i++)
        {
            yield return (i, Times[i % Capacity], Lines[i % Capacity]);
        }
    }
}

/// <summary>The commands every game with the bridge has: state, logs, the UI tree, input, screenshots, navigation, restart.</summary>
public static class GameCommands
{
    private static GameTarget T => GameBridge.Target;

    public static void Register(CommandRegistry r)
    {
        r.Add(new CommandSpec { Name = "ping", Summary = "pong: the path to the game works", Flags = CommandFlags.ReadOnly, Handler = c => c.Out.Append("pong\n") });
        r.Add(new CommandSpec
        {
            Name = "game.commands",
            Summary = "The game's commands, described (for the host's proxies)",
            Flags = CommandFlags.ReadOnly,
            Handler = c =>
            {
                string catalog = Catalog(r);
                c.Data["commands"] = JsonNode.Parse(catalog);
                c.Out.Append(r.All().Count).Append(" commands\n");
            },
        });
        r.Add(new CommandSpec { Name = "game.status", Summary = "The game: app, page, popups, screens, boot, frame stats", Flags = CommandFlags.ReadOnly, Handler = Status });
        r.Add(new CommandSpec
        {
            Name = "game.logs",
            Summary = "Lines the game logged",
            Args = new[]
            {
                CommandArg.Opt("--last", "how many (300)", ArgKind.Int),
                CommandArg.Opt("--since", "from this line number (data.next of an earlier call)", ArgKind.Int),
                CommandArg.Opt("--grep", "only lines with this text"),
                CommandArg.Flag("--errors", "only lines that look like errors"),
            },
            Flags = CommandFlags.ReadOnly,
            Handler = Logs,
        });
        r.Add(new CommandSpec
        {
            Name = "game.ready",
            Summary = "Wait until the game is idle: boot over, no page switch, no restart waiting",
            Args = new[] { CommandArg.Opt("--timeout", "seconds (30)", ArgKind.Number) },
            Flags = CommandFlags.ReadOnly,
            Handler = Ready,
        });
        r.Add(new CommandSpec { Name = "game.counts", Summary = "What a restart must give back: event readers, textures, surfaces, managed memory", Flags = CommandFlags.ReadOnly, Handler = Counts });
        r.Add(new CommandSpec { Name = "game.gc", Summary = "Managed memory before and after a full compacting collection: what is live and what was garbage", Handler = Collect });
        r.Add(new CommandSpec
        {
            Name = "ui.tree",
            Summary = "The UI tree on screen: types, names, classes, boxes, text",
            Args = new[]
            {
                CommandArg.Opt("--from", "start at the element with this name"),
                CommandArg.Opt("--depth", "levels to show (all)", ArgKind.Int),
                CommandArg.Flag("--all", "also hidden (collapsed) subtrees"),
            },
            Flags = CommandFlags.ReadOnly,
            Handler = Tree,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.find",
            Summary = "Elements by name, .class or Type",
            Args = new[] { CommandArg.Pos("query", "name, .class or a type name") },
            Flags = CommandFlags.ReadOnly,
            Handler = Find,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.text",
            Summary = "The text of an element (or a field's value)",
            Args = new[] { CommandArg.Pos("name", "element: a name, a type, or classes (.a.b); :N for the Nth on screen") },
            Flags = CommandFlags.ReadOnly,
            Handler = Text,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.inspect",
            Summary = "An element: box, classes, computed style",
            Args = new[] { CommandArg.Pos("name", "element: a name, a type, or classes (.a.b); :N for the Nth on screen") },
            Flags = CommandFlags.ReadOnly,
            Handler = Inspect,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.click",
            Summary = "Click an element on screen (press and release at its centre, as a finger would)",
            Args = new[] { CommandArg.Pos("name", "element: a name, a type, or classes (.a.b); :N for the Nth on screen") },
            Handler = Click,
        });
        r.Add(new CommandSpec
        {
            Name = "textures",
            Summary = "Images in video memory: path, size, format as uploaded, levels, bytes (largest first) and totals",
            Args = new[] { CommandArg.Opt("--top", "how many to list (20; 0 — totals only)", ArgKind.Int) },
            Flags = CommandFlags.ReadOnly,
            Handler = TexturesInMemory,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.pointer",
            Summary = "Raw pointer input at a point of the root: down, move, up, wheel, tap, drag (mouse, or a finger of a touch screen)",
            Args = new[]
            {
                CommandArg.Pos("action", "down | move | up | wheel | tap | drag"),
                CommandArg.Pos("x", "x in layout units of the root"),
                CommandArg.Pos("y", "y in layout units of the root"),
                CommandArg.Opt("--to", "drag: where to, \"x,y\""),
                CommandArg.Opt("--steps", "drag: moves on the way (default 8)", ArgKind.Int),
                CommandArg.Opt("--button", "mouse button: 1 primary (default), 2 middle, 3 secondary", ArgKind.Int),
                CommandArg.Opt("--dy", "wheel: positive = away from the user (default 1)"),
                CommandArg.Opt("--finger", "a finger of a touch screen (slot 0..9) instead of the mouse; slot 0 also moves the pointer, as on a device", ArgKind.Int),
            },
            Handler = Pointer,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.type",
            Summary = "Type text into a field (it is focused first)",
            Args = new[] { CommandArg.Pos("name", "field: a name, or classes (.a.b); :N for the Nth on screen"), new CommandArg { Name = "text", Help = "the text", Required = true, Rest = true }, CommandArg.Flag("--clear", "empty the field first") },
            Handler = Type,
        });
        r.Add(new CommandSpec
        {
            Name = "ui.set",
            Summary = "Change an element live: text, classes, inline style",
            Args = new[]
            {
                CommandArg.Pos("name", "element: a name, a type, or classes (.a.b); :N for the Nth on screen"),
                CommandArg.Opt("--text", "new text"),
                CommandArg.Opt("--add-class", "a class to add"),
                CommandArg.Opt("--remove-class", "a class to remove"),
                CommandArg.Opt("--style", "inline style, as in a style attribute (\"color: red; width: 50%\")"),
            },
            Handler = Set,
        });
        r.Add(new CommandSpec { Name = "ui.shot", Summary = "Screenshot of the next frame (PNG)", Flags = CommandFlags.ReadOnly, Handler = Shot });
        r.Add(new CommandSpec { Name = "views.state", Summary = "Pages, history, popups, fragments and screens", Flags = CommandFlags.ReadOnly, Handler = ViewsState });
        r.Add(new CommandSpec
        {
            Name = "views.page",
            Summary = "Go to a page (waits for the switch to end)",
            Args = new[] { CommandArg.Pos("id", "page id"), CommandArg.Flag("--screen", "under the loading screen") },
            Handler = Page,
        });
        r.Add(new CommandSpec { Name = "views.popup", Summary = "Open a popup", Args = new[] { CommandArg.Pos("id", "popup id") }, Handler = Popup });
        r.Add(new CommandSpec { Name = "views.back", Summary = "«Back», as the system key does", Handler = Back });
        r.Add(new CommandSpec
        {
            Name = "views.error",
            Summary = "Show the error screen",
            Args = new[] { new CommandArg { Name = "text", Help = "the message", Required = true, Rest = true } },
            Handler = Error,
        });
        r.Add(new CommandSpec
        {
            Name = "app.restart",
            Summary = "Restart the app in its process (waits for the boot to end)",
            Args = new[] { CommandArg.Opt("--reason", "user (default), critical, update, server, custom") },
            Handler = Restart,
        });
        r.Add(new CommandSpec { Name = "app.quit", Summary = "Close the game", Handler = c => AppLoop.Quit() });
    }

    private static string Catalog(CommandRegistry r)
    {
        using var stream = new System.IO.MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(stream))
        {
            r.WriteCatalog(w);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // ------------------------------------------------------------------ helpers

    private static bool Need(CommandCall c, out UiSurface surface)
    {
        surface = T.Surface!;
        if (surface != null)
        {
            return true;
        }

        c.Fail(Exit.Failed, "the game has no UI yet", Reasons.NotFound);
        return false;
    }

    private static bool NeedViews(CommandCall c, out AppViews views)
    {
        views = T.Views!;
        if (views != null)
        {
            return true;
        }

        c.Fail(Exit.Failed, "the game has no views", Reasons.NotFound);
        return false;
    }

    /// <summary>
    /// An element on screen (not inside a collapsed subtree) by a selector: a name or a type name, or classes
    /// (".menu-option", ".bf-cut.bf-play: both"); ":N" after it takes the Nth match on screen (1 = the first). -1 when
    /// there is none. Elements made by code have no names: classes find them.
    /// </summary>
    private static int Visible(UiTree t, int root, string selector)
    {
        int nth = 1;
        int colon = selector.LastIndexOf(':');
        if (colon > 0 && int.TryParse(selector.AsSpan(colon + 1), out int n) && n > 0)
        {
            nth = n;
            selector = selector.Substring(0, colon);
        }

        int[] classes = Array.Empty<int>();
        int id = UiNames.None;
        if (selector.StartsWith('.'))
        {
            string[] parts = selector.Split('.', StringSplitOptions.RemoveEmptyEntries);
            classes = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                classes[i] = UiNames.Find(parts[i]);
                if (classes[i] == UiNames.None)
                {
                    return -1;
                }
            }
        }
        else
        {
            id = UiNames.Find(selector);
            if (id == UiNames.None)
            {
                return -1;
            }
        }

        int found = -1;
        Walk(t, root, false, (e, _) =>
        {
            if (found >= 0)
            {
                return;
            }

            bool match = classes.Length > 0 ? Array.TrueForAll(classes, c => t.HasClass(e, c)) : t.ElementName[e] == id || t.TypeName[e] == id;
            if (match && --nth == 0)
            {
                found = e;
            }
        });
        return found;
    }

    /// <summary>Pre-order walk; collapsed subtrees are skipped unless <paramref name="all"/>.</summary>
    private static void Walk(UiTree t, int root, bool all, Action<int, int> visit, int maxDepth = int.MaxValue)
    {
        var stack = new Stack<(int, int)>();
        stack.Push((root, 0));
        while (stack.Count > 0)
        {
            (int e, int depth) = stack.Pop();
            if (!all && (t.Collapsed[e] || t.Display[e] == Display.None))
            {
                continue;
            }

            visit(e, depth);
            if (depth >= maxDepth)
            {
                continue;
            }

            var children = new List<int>();
            for (int k = t.FirstChild[e]; k >= 0; k = t.NextSibling[k])
            {
                children.Add(k);
            }

            for (int k = children.Count - 1; k >= 0; k--)
            {
                stack.Push((children[k], depth + 1));
            }
        }
    }

    private static string Classes(UiTree t, int e)
    {
        var b = new StringBuilder();
        foreach (int c in t.ClassesOf(e))
        {
            b.Append(b.Length > 0 ? " " : "").Append(UiNames.Get(c));
        }

        return b.ToString();
    }

    private static JsonObject Describe(UiTree t, int e, int depth)
    {
        var o = new JsonObject
        {
            ["depth"] = depth,
            ["type"] = UiNames.Get(t.TypeName[e]),
            ["x"] = Math.Round(t.RectX[e], 1),
            ["y"] = Math.Round(t.RectY[e], 1),
            ["w"] = Math.Round(t.RectW[e], 1),
            ["h"] = Math.Round(t.RectH[e], 1),
        };
        if (t.ElementName[e] != 0)
        {
            o["name"] = UiNames.Get(t.ElementName[e]);
        }

        string classes = Classes(t, e);
        if (classes.Length > 0)
        {
            o["classes"] = classes;
        }

        ReadOnlySpan<char> text = t.TextOf(e);
        if (text.Length > 0)
        {
            o["text"] = text.ToString();
        }

        if (t.Collapsed[e] || t.Display[e] == Display.None)
        {
            o["hidden"] = true;
        }

        return o;
    }

    private static void Add(JsonArray a, JsonNode? n) => a.Add(n);

    private static string F(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ state

    private static void Status(CommandCall c)
    {
        ref readonly FrameStats st = ref AppFrame.Stats;
        c.Data["app"] = GameBridge.App;
        c.Data["pid"] = Environment.ProcessId;
        c.Data["platform"] = GameBridge.IsAndroid ? "android" : OperatingSystem.IsWindows() ? "windows" : "other";
        c.Data["frames"] = st.Frames;
        c.Data["fps"] = Math.Round(st.Fps, 1);
        c.Data["cpuPercent"] = Math.Round(st.CpuPercent, 1);
        c.Out.Append(GameBridge.App).Append(" (pid ").Append(Environment.ProcessId).Append("), frames ").Append(st.Frames)
            .Append(", ").Append(F(st.Fps)).Append(" fps, CPU ").Append(F(st.CpuPercent)).Append("%\n");
        // what keeps the app drawing, over the last second
        FrameReasonCounts r = st.ReasonsPerSecond;
        c.Data["reasons"] = new JsonObject
        {
            ["ui"] = r.Ui, ["animation"] = r.Animation, ["timer"] = r.Timer, ["request"] = r.Request,
            ["continuous"] = r.Continuous, ["window"] = r.Window,
        };
        c.Data["updatesWithoutFrame"] = Math.Round(st.UpdatesWithoutFramePerSecond, 1);
        c.Out.Append("frames/s by reason: ui ").Append(r.Ui).Append(", animation ").Append(r.Animation).Append(", timer ").Append(r.Timer)
            .Append(", request ").Append(r.Request).Append(", continuous ").Append(r.Continuous).Append(", window ").Append(r.Window)
            .Append("; updates without a frame ").Append(F(st.UpdatesWithoutFramePerSecond)).Append("/s\n");
        ref readonly FixedStep ticks = ref AppRunner.Ticks;
        if (ticks.IsSet)
        {
            c.Data["tickRate"] = Math.Round(1 / ticks.Step, 2);
            c.Data["ticks"] = ticks.Steps;
            c.Data["ticksDropped"] = ticks.Dropped;
            c.Out.Append("ticks ").Append(F((float)(1 / ticks.Step))).Append(" Hz: ").Append(ticks.Steps).Append(" given, ")
                .Append(ticks.Dropped).Append(" dropped\n");
        }
        if (T.Views is { } v)
        {
            c.Data["page"] = v.CurrentPage.IsNone ? null : v.IdOf(v.CurrentPage);
            c.Data["popup"] = v.TopPopup.IsNone ? null : v.IdOf(v.TopPopup);
            c.Data["loading"] = v.IsLoadingVisible;
            c.Data["error"] = v.IsErrorVisible;
            c.Data["critical"] = v.IsCriticalVisible;
            c.Data["changingPage"] = v.IsChangingPage;
            c.Out.Append("page ").Append(v.CurrentPage.IsNone ? "-" : v.IdOf(v.CurrentPage))
                .Append(", popup ").Append(v.TopPopup.IsNone ? "-" : v.IdOf(v.TopPopup))
                .Append(v.IsLoadingVisible ? ", loading" : "").Append(v.IsErrorVisible ? ", error" : "").Append(v.IsCriticalVisible ? ", CRITICAL" : "").Append('\n');
        }

        if (T.Boot is { } b)
        {
            c.Data["boot"] = b.State.ToString().ToLowerInvariant();
            c.Out.Append("boot ").Append(b.State.ToString().ToLowerInvariant()).Append('\n');
        }

        c.Data["restarts"] = AppRestart.Last.Count;
    }

    private static void Logs(CommandCall c)
    {
        int last = Math.Clamp(c.Int("--last", 300), 1, 2000);
        long since = c.Has("--since") ? c.Int("--since") : Math.Max(0, GameLog.Next - last);
        string? grep = c.Get("--grep");
        bool errors = c.Flag("--errors");
        var rows = new JsonArray();
        foreach ((long seq, double time, string text) in GameLog.Since(since))
        {
            if (grep != null && !text.Contains(grep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (errors && !(text.Contains("error", StringComparison.OrdinalIgnoreCase) || text.Contains("exception", StringComparison.OrdinalIgnoreCase)
                || text.Contains("failed", StringComparison.OrdinalIgnoreCase) || text.Contains("LEAK", StringComparison.Ordinal)))
            {
                continue;
            }

            Add(rows, text);
            c.Out.Append(seq).Append(' ').Append(time.ToString("F2", CultureInfo.InvariantCulture)).Append(' ').Append(text).Append('\n');
        }

        c.Data["rows"] = rows.Count;
        c.Data["next"] = GameLog.Next;
        c.Data["lines"] = rows;
    }

    private static void Ready(CommandCall c)
    {
        double until = AppFrame.Now + c.Number("--timeout", 30);
        c.Continue(call =>
        {
            bool busy = AppRestart.IsRequested || T.Boot is { State: BootState.Running } || T.Views is { IsChangingPage: true };
            if (busy && AppFrame.Now < until)
            {
                AppFrame.WakeAt(AppFrame.Now + 0.02);
                return false;
            }

            if (busy)
            {
                call.Fail(Exit.Timeout, "the game is still busy", Reasons.Timeout);
                return true;
            }

            call.Data["boot"] = T.Boot?.State.ToString().ToLowerInvariant();
            call.Data["page"] = T.Views is { } v && !v.CurrentPage.IsNone ? v.IdOf(v.CurrentPage) : null;
            call.Out.Append("ready").Append(T.Boot != null ? ", boot " + T.Boot.State.ToString().ToLowerInvariant() : "").Append('\n');
            return true;
        });
    }

    private static void Counts(CommandCall c)
    {
        c.Data["eventReaders"] = EventReaders.Total;
        c.Data["textures"] = Nx.TextureLive();
        c.Data["surfaces"] = AppLoop.SurfaceCount;
        c.Data["managedBytes"] = GC.GetTotalMemory(false);
        c.Data["restarts"] = AppRestart.Last.Count;
        c.Out.Append("event readers ").Append(EventReaders.Total).Append(", textures ").Append(Nx.TextureLive())
            .Append(", surfaces ").Append(AppLoop.SurfaceCount).Append(", managed ").Append(GC.GetTotalMemory(false) / 1024).Append(" KB, restarts ")
            .Append(AppRestart.Last.Count).Append('\n');
    }

    private static void Collect(CommandCall c)
    {
        long before = GC.GetTotalMemory(false);
        GCMemoryInfo was = GC.GetGCMemoryInfo();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        long after = GC.GetTotalMemory(false);
        GCMemoryInfo now = GC.GetGCMemoryInfo();
        c.Data["before"] = before;
        c.Data["after"] = after;
        c.Data["committedBefore"] = was.TotalCommittedBytes;
        c.Data["committedAfter"] = now.TotalCommittedBytes;
        c.Data["collections"] = GC.CollectionCount(0);
        c.Out.Append("managed ").Append(before / 1024).Append(" KB → ").Append(after / 1024).Append(" KB live; committed ")
            .Append(was.TotalCommittedBytes / 1024).Append(" KB → ").Append(now.TotalCommittedBytes / 1024).Append(" KB; gen0 collections ")
            .Append(GC.CollectionCount(0) - 1).Append(" before this one\n");
    }

    // ------------------------------------------------------------------ UI

    private static void Tree(CommandCall c)
    {
        if (!Need(c, out UiSurface s))
        {
            return;
        }

        UiTree t = s.Tree;
        int root = s.Root;
        if (c.Get("--from") is { } from)
        {
            root = Visible(t, s.Root, from);
            if (root < 0)
            {
                c.Fail(Exit.Failed, "no element \"" + from + "\" on screen", Reasons.NotFound);
                return;
            }
        }

        var list = new JsonArray();
        Walk(t, root, c.Flag("--all"), (e, depth) =>
        {
            Add(list, Describe(t, e, depth));
            c.Out.Append(' ', depth * 2).Append(UiNames.Get(t.TypeName[e]));
            if (t.ElementName[e] != 0)
            {
                c.Out.Append('#').Append(UiNames.Get(t.ElementName[e]));
            }

            string classes = Classes(t, e);
            if (classes.Length > 0)
            {
                c.Out.Append(" .").Append(classes.Replace(" ", " .", StringComparison.Ordinal));
            }

            c.Out.Append(' ').Append(F(t.RectX[e])).Append(',').Append(F(t.RectY[e])).Append(' ').Append(F(t.RectW[e])).Append('x').Append(F(t.RectH[e]));
            ReadOnlySpan<char> text = t.TextOf(e);
            if (text.Length > 0)
            {
                c.Out.Append(" \"").Append(text.Length > 60 ? text.Slice(0, 60) : text).Append('"');
            }

            c.Out.Append('\n');
        }, c.Has("--depth") ? c.Int("--depth") : int.MaxValue);
        c.Data["count"] = list.Count;
        c.Data["elements"] = list;
    }

    private static void Find(CommandCall c)
    {
        if (!Need(c, out UiSurface s))
        {
            return;
        }

        UiTree t = s.Tree;
        string q = c.Text("query");
        int cls = q.StartsWith('.') ? UiNames.Find(q.Substring(1)) : UiNames.None;
        int name = UiNames.Find(q);
        var list = new JsonArray();
        Walk(t, s.Root, true, (e, depth) =>
        {
            bool match = q.StartsWith('.') ? cls != UiNames.None && t.ClassesOf(e).IndexOf(cls) >= 0
                : name != UiNames.None && (t.ElementName[e] == name || t.TypeName[e] == name);
            if (match)
            {
                Add(list, Describe(t, e, depth));
                c.Out.Append(UiNames.Get(t.TypeName[e])).Append(t.ElementName[e] != 0 ? "#" + UiNames.Get(t.ElementName[e]) : "")
                    .Append(' ').Append(F(t.RectX[e])).Append(',').Append(F(t.RectY[e])).Append(' ').Append(F(t.RectW[e])).Append('x').Append(F(t.RectH[e]))
                    .Append(t.Collapsed[e] || t.Display[e] == Display.None ? " (hidden)" : "").Append('\n');
            }
        });
        c.Data["count"] = list.Count;
        c.Data["elements"] = list;
        if (list.Count == 0)
        {
            c.Out.Append("nothing\n");
        }
    }

    private static int Target(CommandCall c, UiSurface s)
    {
        int e = Visible(s.Tree, s.Root, c.Text("name"));
        if (e < 0)
        {
            c.Fail(Exit.Failed, "no element \"" + c.Text("name") + "\" on screen", Reasons.NotFound);
        }

        return e;
    }

    private static void Text(CommandCall c)
    {
        if (!Need(c, out UiSurface s) || Target(c, s) is var e && e < 0)
        {
            return;
        }

        string text = s.Tree.Control[e] == UiControl.TextField ? UiControls.GetTextFieldValue(s.Tree, e).ToString() : s.Tree.TextOf(e).ToString();
        if (text.Length == 0)
        {
            // a control keeps its text in a child (Button label, Label inside a field)
            Walk(s.Tree, e, false, (k, _) =>
            {
                if (text.Length == 0 && s.Tree.TextOf(k).Length > 0)
                {
                    text = s.Tree.TextOf(k).ToString();
                }
            });
        }

        c.Data["text"] = text;
        c.Out.Append(text).Append('\n');
    }

    private static void Inspect(CommandCall c)
    {
        if (!Need(c, out UiSurface s) || Target(c, s) is var e && e < 0)
        {
            return;
        }

        UiTree t = s.Tree;
        JsonObject o = Describe(t, e, 0);
        var style = new JsonObject
        {
            ["display"] = t.Display[e].ToString().ToLowerInvariant(),
            ["width"] = t.Width[e].ToString(),
            ["height"] = t.Height[e].ToString(),
            ["background-color"] = Color(t.BackgroundColor[e]),
            ["color"] = Color(t.Color[e]),
            ["font-size"] = t.FontSize[e],
            ["opacity"] = t.Opacity[e],
        };
        o["style"] = style;
        o["clickable"] = (t.Interact[e] & UiInteract.Clickable) != 0;
        c.Data["element"] = o;
        c.Out.Append(o.ToJsonString()).Append('\n');
    }

    private static string Color(Color4 c) => FormattableString.Invariant($"rgba({Math.Round(c.R * 255)}, {Math.Round(c.G * 255)}, {Math.Round(c.B * 255)}, {Math.Round(c.A, 3)})");

    /// <summary> The centre of an element where it is drawn: offsets and transforms (scale, rotate) of it and its ancestors applied. </summary>
    private static void Centre(UiTree t, int e, out float x, out float y)
    {
        UiAffine m = UiHit.ToRoot(t, e);
        float cx = t.RectW[e] / 2, cy = t.RectH[e] / 2;
        x = m.X(cx, cy);
        y = m.Y(cx, cy);
    }

    private static void Click(CommandCall c)
    {
        if (!Need(c, out UiSurface s) || Target(c, s) is var e && e < 0)
        {
            return;
        }

        UiTree t = s.Tree;
        Centre(t, e, out float x, out float y);
        s.Input.PointerMove(x, y);
        s.Input.PointerDown(x, y, 1, true);
        s.Input.PointerUp(x, y, 1, true);
        c.Data["x"] = Math.Round(x, 1);
        c.Data["y"] = Math.Round(y, 1);
        c.Out.Append("clicked ").Append(c.Text("name")).Append(" at ").Append(F(x)).Append(',').Append(F(y)).Append('\n');
        WaitUpdates(c, 2);
    }

    private static unsafe void TexturesInMemory(CommandCall c)
    {
        AppImages? images = AppRunner.Images;
        if (images == null)
        {
            c.Fail(Exit.Failed, "no app is running on AppRunner (its image cache is where the textures are)", Reasons.NotFound);
            return;
        }

        var rows = new List<(string Path, NxTextureInfo Info)>();
        images.Each((path, image) =>
        {
            NxTextureInfo info;
            if (image.Texture != 0 && Nx.TextureGetInfo(image.Texture, &info) != 0)
            {
                rows.Add((path, info));
            }
        });
        rows.Sort((a, b) => b.Info.Bytes.CompareTo(a.Info.Bytes));
        long total = 0;
        var byFormat = new SortedDictionary<string, (int Count, long Bytes)>(StringComparer.Ordinal);
        foreach ((_, NxTextureInfo info) in rows)
        {
            total += info.Bytes;
            string f = NxTextureFormat.Name(info.Format);
            byFormat.TryGetValue(f, out (int Count, long Bytes) v);
            byFormat[f] = (v.Count + 1, v.Bytes + info.Bytes);
        }

        int top = c.Int("--top", 20);
        var list = new JsonArray();
        for (int i = 0; i < rows.Count && i < top; i++)
        {
            (string path, NxTextureInfo info) = rows[i];
            c.Out.Append(path).Append("  ").Append(info.Width).Append('x').Append(info.Height).Append(' ')
                .Append(NxTextureFormat.Name(info.Format)).Append(info.Mips > 1 ? ", " + info.Mips + " levels" : "").Append(", ")
                .Append(F((float)(info.Bytes / 1048576.0))).Append(" MB\n");
            list.Add((JsonNode)new JsonObject
            {
                ["path"] = path,
                ["width"] = info.Width,
                ["height"] = info.Height,
                ["format"] = NxTextureFormat.Name(info.Format),
                ["mips"] = info.Mips,
                ["bytes"] = info.Bytes,
            });
        }

        c.Out.Append(rows.Count).Append(" textures, ").Append(F((float)(total / 1048576.0))).Append(" MB");
        foreach (KeyValuePair<string, (int Count, long Bytes)> f in byFormat)
        {
            c.Out.Append("; ").Append(f.Key).Append(' ').Append(f.Value.Count).Append(" (").Append(F((float)(f.Value.Bytes / 1048576.0))).Append(" MB)");
        }

        c.Out.Append('\n');
        c.Data["count"] = rows.Count;
        c.Data["bytes"] = total;
        c.Data["textures"] = list;
    }

    private static void Pointer(CommandCall c)
    {
        if (!Need(c, out UiSurface s))
        {
            return;
        }

        UiInput input = s.Input;
        string action = c.Text("action");
        float x = (float)c.Number("x"), y = (float)c.Number("y");
        int button = c.Int("--button", 1);
        int finger = c.Has("--finger") ? c.Int("--finger") : -1;
        if (finger > 9)
        {
            c.Fail(Exit.BadArgs, "--finger: a slot 0..9", Reasons.BadRequest);
            return;
        }

        switch (action)
        {
            case "down":
                Press(input, UiPointerKind.Down, x, y, button, finger);
                break;
            case "move":
                Press(input, UiPointerKind.Move, x, y, button, finger);
                break;
            case "up":
                Press(input, UiPointerKind.Up, x, y, button, finger);
                break;
            case "tap":
                Press(input, UiPointerKind.Move, x, y, button, finger);
                Press(input, UiPointerKind.Down, x, y, button, finger);
                Press(input, UiPointerKind.Up, x, y, button, finger);
                break;
            case "wheel":
                input.PointerMove(x, y);
                input.Wheel(x, y, 0, (float)c.Number("--dy", 1));
                break;
            case "drag":
                string[] to = c.Text("--to").Split(',');
                if (to.Length != 2 || !float.TryParse(to[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                    || !float.TryParse(to[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty))
                {
                    c.Fail(Exit.BadArgs, "drag needs --to x,y", Reasons.BadRequest);
                    return;
                }

                int steps = Math.Clamp(c.Int("--steps", 8), 1, 200);
                Press(input, UiPointerKind.Move, x, y, button, finger);
                Press(input, UiPointerKind.Down, x, y, button, finger);
                for (int i = 1; i <= steps; i++)
                {
                    Press(input, UiPointerKind.Move, x + (tx - x) * i / steps, y + (ty - y) * i / steps, button, finger);
                }

                Press(input, UiPointerKind.Up, tx, ty, button, finger);
                break;
            default:
                c.Fail(Exit.BadArgs, "action: down, move, up, wheel, tap or drag", Reasons.BadRequest);
                return;
        }

        c.Out.Append(action).Append(" at ").Append(F(x)).Append(',').Append(F(y)).Append('\n');
        WaitUpdates(c, 2);
    }

    /// <summary> One pointer step as the app loop gives it: a finger reports itself, and slot 0 also drives the pointer. </summary>
    private static void Press(UiInput input, UiPointerKind kind, float x, float y, int button, int finger)
    {
        if (finger >= 0)
        {
            input.Finger(kind, finger, x, y);
            if (finger != 0)
            {
                return;
            }
        }

        bool touch = finger >= 0;
        switch (kind)
        {
            case UiPointerKind.Down:
                input.PointerDown(x, y, button, touch);
                break;
            case UiPointerKind.Up:
                input.PointerUp(x, y, button, touch);
                break;
            default:
                input.PointerMove(x, y);
                break;
        }
    }

    private static void Type(CommandCall c)
    {
        if (!Need(c, out UiSurface s) || Target(c, s) is var e && e < 0)
        {
            return;
        }

        UiTree t = s.Tree;
        Centre(t, e, out float x, out float y);
        s.Input.PointerDown(x, y, 1, true);
        s.Input.PointerUp(x, y, 1, true);
        if (c.Flag("--clear") && t.Control[e] == UiControl.TextField)
        {
            UiControls.SetTextFieldValue(t, e, ReadOnlySpan<char>.Empty);
        }

        s.Input.TextInput(Encoding.UTF8.GetBytes(c.Text("text")));
        c.Out.Append("typed into ").Append(c.Text("name")).Append('\n');
        WaitUpdates(c, 2);
    }

    /// <summary>Ends the call after the app has run <paramref name="n"/> more updates (it saw the input and reacted).</summary>
    private static void WaitUpdates(CommandCall c, int n)
    {
        long until = GameBridge.UpdateCount + n;
        AppFrame.Request();
        AppFrame.WakeAt(AppFrame.Now);
        c.Continue(_ =>
        {
            AppFrame.WakeAt(AppFrame.Now);
            return GameBridge.UpdateCount >= until;
        });
    }

    private static void Set(CommandCall c)
    {
        if (!Need(c, out UiSurface s) || Target(c, s) is var e && e < 0)
        {
            return;
        }

        UiTree t = s.Tree;
        if (c.Get("--text") is { } text)
        {
            t.SetText(e, text);
        }

        if (c.Get("--add-class") is { } add)
        {
            t.AddClass(e, add);
        }

        if (c.Get("--remove-class") is { } remove)
        {
            t.RemoveClass(e, remove);
        }

        if (c.Get("--style") is { } css)
        {
            UiStyleSheet inline = UssParser.ParseInline(css, "bridge");
            if (inline.HasErrors)
            {
                c.Fail(Exit.BadArgs, "style: " + inline.Diagnostics[0].Message, Reasons.BadRequest);
                return;
            }

            t.SetInlineStyle(e, inline);
        }

        AppFrame.Request();
        c.Out.Append("changed ").Append(c.Text("name")).Append('\n');
        WaitUpdates(c, 1);
    }

    private static unsafe void Shot(CommandCall c)
    {
        Nx.CaptureRequest();
        AppFrame.Request();
        AppFrame.WakeAt(AppFrame.Now);
        c.Continue(call =>
        {
            int w, h;
            void* pixels = Nx.CaptureTake(&w, &h);
            if (pixels == null)
            {
                AppFrame.Request();
                return false;
            }

            try
            {
                byte[] png = Png.Encode(new ReadOnlySpan<byte>(pixels, w * h * 4), w, h);
                call.Artifacts.Add(new Artifact { Name = "shot.png", Kind = "image/png", Bytes = png });
                call.Data["width"] = w;
                call.Data["height"] = h;
                call.Out.Append("screenshot ").Append(w).Append('x').Append(h).Append(", ").Append(png.Length / 1024).Append(" KB\n");
            }
            finally
            {
                Nx.Free(pixels);
            }

            return true;
        });
    }

    // ------------------------------------------------------------------ views

    private static void ViewsState(CommandCall c)
    {
        if (!NeedViews(c, out AppViews v))
        {
            return;
        }

        c.Data["page"] = v.CurrentPage.IsNone ? null : v.IdOf(v.CurrentPage);
        var history = new JsonArray();
        foreach (int slot in v.History)
        {
            Add(history, v.Ids[slot]);
        }

        var popups = new JsonArray();
        foreach (int slot in v.PopupStack)
        {
            Add(popups, v.Ids[slot]);
        }

        var fragments = new JsonArray();
        for (int slot = v.PageCount + v.PopupCount; slot < v.Count; slot++)
        {
            if (v.IsVisible(slot))
            {
                Add(fragments, v.Ids[slot]);
            }
        }

        c.Data["history"] = history;
        c.Data["popups"] = popups;
        c.Data["fragments"] = fragments;
        c.Data["loading"] = v.IsLoadingVisible;
        c.Data["error"] = v.IsErrorVisible;
        c.Data["critical"] = v.IsCriticalVisible;
        c.Out.Append("page ").Append(c.Data["page"]?.ToString() ?? "-").Append(", history [").Append(string.Join(", ", ToStrings(history)))
            .Append("], popups [").Append(string.Join(", ", ToStrings(popups))).Append("], fragments [").Append(string.Join(", ", ToStrings(fragments))).Append("]\n");
    }

    private static IEnumerable<string> ToStrings(JsonArray a)
    {
        foreach (JsonNode? n in a)
        {
            yield return n?.ToString() ?? "";
        }
    }

    private static void Page(CommandCall c)
    {
        if (!NeedViews(c, out AppViews v))
        {
            return;
        }

        if (!v.TryFindPage(c.Text("id"), out PageId page))
        {
            c.Fail(Exit.BadArgs, "no page \"" + c.Text("id") + "\"", Reasons.NotFound);
            return;
        }

        v.SwitchToPage(page, c.Flag("--screen"));
        WaitIdle(c, v);
    }

    private static void Popup(CommandCall c)
    {
        if (!NeedViews(c, out AppViews v))
        {
            return;
        }

        if (!v.TryFindPopup(c.Text("id"), out PopupId popup))
        {
            c.Fail(Exit.BadArgs, "no popup \"" + c.Text("id") + "\"", Reasons.NotFound);
            return;
        }

        if (!v.OpenPopup(popup))
        {
            c.Fail(Exit.Failed, "the popup did not open: " + string.Join("; ", v.Problems), Reasons.NotFound);
            return;
        }

        WaitIdle(c, v);
    }

    private static void Back(CommandCall c)
    {
        if (NeedViews(c, out AppViews v))
        {
            c.Data["handled"] = v.Back(systemKey: true);
            WaitIdle(c, v);
        }
    }

    private static void Error(CommandCall c)
    {
        if (NeedViews(c, out AppViews v))
        {
            v.ShowError(c.Text("text"));
            WaitIdle(c, v);
        }
    }

    /// <summary>Ends the call once no page switch is in progress and a frame shows the result.</summary>
    private static void WaitIdle(CommandCall c, AppViews v)
    {
        long after = GameBridge.UpdateCount + 1;
        AppFrame.WakeAt(AppFrame.Now);
        c.Continue(call =>
        {
            if (v.IsChangingPage || GameBridge.UpdateCount < after)
            {
                AppFrame.WakeAt(AppFrame.Now);
                return false;
            }

            call.Data["page"] = v.CurrentPage.IsNone ? null : v.IdOf(v.CurrentPage);
            call.Data["popup"] = v.TopPopup.IsNone ? null : v.IdOf(v.TopPopup);
            call.Out.Append("page ").Append(call.Data["page"]?.ToString() ?? "-").Append(", popup ").Append(call.Data["popup"]?.ToString() ?? "-").Append('\n');
            return true;
        });
    }

    private static void Restart(CommandCall c)
    {
        RestartReason reason = c.Text("--reason", "user") switch
        {
            "critical" => RestartReason.Critical,
            "update" => RestartReason.Update,
            "server" => RestartReason.Server,
            "custom" => RestartReason.Custom,
            _ => RestartReason.User,
        };
        int before = AppRestart.Last.Count;
        AppRestart.Request(reason);
        c.Continue(call =>
        {
            if (AppRestart.Last.Count == before || T.Boot is { State: BootState.Running })
            {
                AppFrame.WakeAt(AppFrame.Now);
                return false;
            }

            call.Data["restarts"] = AppRestart.Last.Count;
            call.Data["boot"] = T.Boot?.State.ToString().ToLowerInvariant();
            call.Out.Append("restarted (#").Append(AppRestart.Last.Count).Append(", ").Append(AppRestart.Last.Reason).Append("), boot ")
                .Append(T.Boot?.State.ToString().ToLowerInvariant() ?? "-").Append('\n');
            return true;
        });
    }
}
