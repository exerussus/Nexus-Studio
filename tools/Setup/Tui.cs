using System;
using System.Collections.Generic;

namespace NexusStudio.Setup;

/// <summary>Keyboard-driven console screens: checklist, choice, pager.</summary>
internal static class Tui
{
    public static bool CanRun => !Console.IsInputRedirected && !Console.IsOutputRedirected;

    public static void Header(string text)
    {
        Out.Line();
        Out.Color(ConsoleColor.Cyan, "  " + text);
        Out.Color(ConsoleColor.DarkCyan, "  " + new string('-', text.Length));
        Out.Line();
    }

    /// <summary>False on Esc.</summary>
    public static bool Checklist(string title, IReadOnlyList<string> labels, bool[] selected)
    {
        Out.Line(title);
        Out.Color(ConsoleColor.DarkGray, "  Up/Down: move   Space: select   Enter: continue   Esc: cancel");
        int top = Reserve(labels.Count);
        int cur = 0;
        while (true)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                DrawLine(top + i, (i == cur ? "> " : "  ") + (selected[i] ? "[x] " : "[ ] ") + labels[i], i == cur);
            }

            switch (Console.ReadKey(true).Key)
            {
                case ConsoleKey.UpArrow:
                    cur = (cur + labels.Count - 1) % labels.Count;
                    break;
                case ConsoleKey.DownArrow:
                    cur = (cur + 1) % labels.Count;
                    break;
                case ConsoleKey.Spacebar:
                    selected[cur] = !selected[cur];
                    break;
                case ConsoleKey.Enter:
                    Console.SetCursorPosition(0, top + labels.Count);
                    Out.Line();
                    return true;
                case ConsoleKey.Escape:
                    Console.SetCursorPosition(0, top + labels.Count);
                    Out.Line();
                    return false;
            }
        }
    }

    /// <summary>Index of the chosen option, -1 on Esc.</summary>
    public static int Choose(string title, IReadOnlyList<string> options, int start = 0)
    {
        Out.Line(title);
        int top = Reserve(options.Count);
        int cur = start;
        while (true)
        {
            for (int i = 0; i < options.Count; i++)
            {
                DrawLine(top + i, (i == cur ? "> " : "  ") + options[i], i == cur);
            }

            ConsoleKey key = Console.ReadKey(true).Key;
            if (key == ConsoleKey.UpArrow)
            {
                cur = (cur + options.Count - 1) % options.Count;
            }
            else if (key == ConsoleKey.DownArrow)
            {
                cur = (cur + 1) % options.Count;
            }
            else if (key is ConsoleKey.Enter or ConsoleKey.Escape)
            {
                Console.SetCursorPosition(0, top + options.Count);
                Out.Line();
                return key == ConsoleKey.Enter ? cur : -1;
            }
        }
    }

    /// <summary>Shows long text page by page.</summary>
    public static void Pager(string text)
    {
        List<string> lines = Wrap(text, Math.Max(40, Width() - 4));
        int page = Math.Max(5, Console.WindowHeight - 4);
        bool all = false;
        for (int i = 0; i < lines.Count; i++)
        {
            Out.Line("  " + lines[i]);
            if (!all && (i + 1) % page == 0 && i + 1 < lines.Count)
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write($"  -- {i + 1}/{lines.Count} lines -- Enter/Space: next page   A: show the rest --");
                Console.ResetColor();
                ConsoleKey key = Console.ReadKey(true).Key;
                Console.Write("\r" + new string(' ', Width() - 1) + "\r");
                all = key == ConsoleKey.A;
            }
        }

        Out.Line();
    }

    public static void Pause(string text = "Press Enter to close.")
    {
        if (!CanRun)
        {
            return;
        }

        Out.Line();
        Console.Write(text);
        Console.ReadLine();
    }

    private static int Width() => Math.Max(20, Console.WindowWidth);

    private static int Reserve(int lines)
    {
        for (int i = 0; i < lines; i++)
        {
            Console.WriteLine();
        }

        return Math.Max(0, Console.CursorTop - lines);
    }

    private static void DrawLine(int row, string text, bool highlight)
    {
        Console.SetCursorPosition(0, row);
        if (highlight)
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
        }

        int w = Width() - 1;
        Console.Write(text.Length > w ? text[..w] : text.PadRight(w));
        Console.ResetColor();
    }

    private static List<string> Wrap(string text, int width)
    {
        var result = new List<string>();
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw.TrimEnd();
            while (line.Length > width)
            {
                int cut = line.LastIndexOf(' ', width);
                if (cut <= 0)
                {
                    cut = width;
                }

                result.Add(line[..cut]);
                line = line[cut..].TrimStart();
            }

            result.Add(line);
        }

        return result;
    }
}
