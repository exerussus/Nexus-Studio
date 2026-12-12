using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>
/// Compares the engine layout with Yoga (the layout engine of UI Toolkit) on random trees: fixtures
/// made by oracle/gen_layout.mjs. Every element's absolute border box must match within a twentieth of a pixel.
/// </summary>
internal static class LayoutOracle
{
    public static void Register()
    {
        string? only = Environment.GetEnvironmentVariable("ORACLE_FILE");
        foreach (string file in only != null ? new[] { only } : new[] { "layout-d1.json", "layout-cases.json" })
        {
            Program.Add("layout oracle: " + file + " matches Yoga", () => Run(file));
        }
    }

    private static void Run(string file)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", file);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, degenerate = 0;
        string? firstFailure = null;
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            if (IsDegenerate(c))
            {
                // Yoga itself overflows to ~1e9 on some random trees (division by tiny flex totals); nothing to compare
                degenerate++;
                continue;
            }

            total++;
            string? err = Check(c);
            if (err != null)
            {
                failed++;
                firstFailure ??= err;
                if (Environment.GetEnvironmentVariable("ORACLE_VERBOSE") == "1")
                {
                    Console.WriteLine("  " + err);
                }
            }
        }

        Console.WriteLine($"  oracle: {total - failed}/{total} cases match ({degenerate} degenerate skipped)");
        Assert.True(failed == 0, $"{failed} of {total} cases differ; first: {firstFailure}");
    }

    private static bool IsDegenerate(JsonElement c)
    {
        foreach (JsonProperty e in c.GetProperty("expected").EnumerateObject())
        {
            for (int k = 0; k < 4; k++)
            {
                float v = e.Value[k].GetSingle();
                if (float.IsNaN(v) || Math.Abs(v) > 100000)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? Check(JsonElement c)
    {
        int id = c.GetProperty("id").GetInt32();
        JsonElement vp = c.GetProperty("viewport");
        float vw = vp[0].GetSingle(), vh = vp[1].GetSingle();
        var t = new UiTree();
        var paths = new System.Collections.Generic.Dictionary<string, int>();
        int root = Build(t, c.GetProperty("tree"), "0", paths);
        UiLayout.Run(t, root, vw, vh, 0);
        foreach (JsonProperty e in c.GetProperty("expected").EnumerateObject())
        {
            int i = paths[e.Name];
            float x = e.Value[0].GetSingle(), y = e.Value[1].GetSingle(), w = e.Value[2].GetSingle(), h = e.Value[3].GetSingle();
            if (Math.Abs(x - t.AbsX[i]) > 0.05f || Math.Abs(y - t.AbsY[i]) > 0.05f || Math.Abs(w - t.LayoutW[i]) > 0.05f || Math.Abs(h - t.LayoutH[i]) > 0.05f)
            {
                return $"case {id} element {e.Name}: yoga [{x} {y} {w} {h}] engine [{t.AbsX[i]} {t.AbsY[i]} {t.LayoutW[i]} {t.LayoutH[i]}]";
            }
        }

        return null;
    }

    private static int Build(UiTree t, JsonElement n, string path, System.Collections.Generic.Dictionary<string, int> paths)
    {
        int i = t.Create();
        paths[path] = i;
        foreach (JsonProperty p in n.GetProperty("style").EnumerateObject())
        {
            Apply(t, i, p.Name, p.Value.GetString() ?? "");
        }

        int k = 0;
        foreach (JsonElement child in n.GetProperty("children").EnumerateArray())
        {
            int ci = Build(t, child, path + "." + k++, paths);
            t.AppendChild(i, ci);
        }

        return i;
    }

    private static Length Len(string v)
    {
        if (v == "auto")
        {
            return Length.Auto;
        }

        if (v.EndsWith('%'))
        {
            return Length.Percent(float.Parse(v[..^1], CultureInfo.InvariantCulture));
        }

        return Length.Px(float.Parse(v.Replace("px", ""), CultureInfo.InvariantCulture));
    }

    private static float Num(string v) => float.Parse(v.Replace("px", ""), CultureInfo.InvariantCulture);

    private static void Apply(UiTree t, int i, string name, string v)
    {
        int b = i * 4;
        switch (name)
        {
            case "width": t.Width[i] = Len(v); break;
            case "height": t.Height[i] = Len(v); break;
            case "min-width": t.MinWidth[i] = Len(v); break;
            case "min-height": t.MinHeight[i] = Len(v); break;
            case "max-width": t.MaxWidth[i] = Len(v); break;
            case "max-height": t.MaxHeight[i] = Len(v); break;
            case "margin-left": t.Margin[b] = Len(v); break;
            case "margin-top": t.Margin[b + 1] = Len(v); break;
            case "margin-right": t.Margin[b + 2] = Len(v); break;
            case "margin-bottom": t.Margin[b + 3] = Len(v); break;
            case "padding-left": t.Padding[b] = Len(v); break;
            case "padding-top": t.Padding[b + 1] = Len(v); break;
            case "padding-right": t.Padding[b + 2] = Len(v); break;
            case "padding-bottom": t.Padding[b + 3] = Len(v); break;
            case "border-left-width": t.Border[b] = Num(v); break;
            case "border-top-width": t.Border[b + 1] = Num(v); break;
            case "border-right-width": t.Border[b + 2] = Num(v); break;
            case "border-bottom-width": t.Border[b + 3] = Num(v); break;
            case "left": t.Inset[b] = Len(v); break;
            case "top": t.Inset[b + 1] = Len(v); break;
            case "right": t.Inset[b + 2] = Len(v); break;
            case "bottom": t.Inset[b + 3] = Len(v); break;
            case "flex-grow": t.Grow[i] = Num(v); break;
            case "flex-shrink": t.Shrink[i] = Num(v); break;
            case "flex-basis": t.Basis[i] = Len(v); break;
            case "position": t.Position[i] = v == "absolute" ? Position.Absolute : Position.Relative; break;
            case "flex-direction":
                t.Direction[i] = v switch { "row" => FlexDirection.Row, "row-reverse" => FlexDirection.RowReverse, "column-reverse" => FlexDirection.ColumnReverse, _ => FlexDirection.Column };
                break;
            case "flex-wrap": t.Wrap[i] = v switch { "wrap" => Wrap.Wrap, "wrap-reverse" => Wrap.WrapReverse, _ => Wrap.NoWrap }; break;
            case "justify-content":
                t.Justify[i] = v switch
                {
                    "center" => Justify.Center, "flex-end" => Justify.FlexEnd, "space-between" => Justify.SpaceBetween,
                    "space-around" => Justify.SpaceAround, "space-evenly" => Justify.SpaceEvenly, _ => Justify.FlexStart,
                };
                break;
            case "align-items": t.AlignItems[i] = AlignOf(v); break;
            case "align-self": t.AlignSelf[i] = AlignOf(v); break;
            case "align-content": t.AlignContent[i] = AlignOf(v); break;
            default: throw new InvalidOperationException("unknown property " + name);
        }
    }

    private static Align AlignOf(string v) => v switch
    {
        "flex-start" => Align.FlexStart,
        "center" => Align.Center,
        "flex-end" => Align.FlexEnd,
        "stretch" => Align.Stretch,
        "space-between" => Align.SpaceBetween,
        "space-around" => Align.SpaceAround,
        _ => Align.Auto,
    };
}
