using System;

namespace NexusStudio.Setup;

internal static class Out
{
    public static void Line(string text = "") => Console.WriteLine(text);

    public static void Title(string text) => Color(ConsoleColor.Cyan, text);

    public static void Ok(string text) => Color(ConsoleColor.Green, text);

    public static void Warn(string text) => Color(ConsoleColor.Yellow, text);

    public static void Error(string text)
    {
        ConsoleColor old = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Error.WriteLine(text);
        Console.ForegroundColor = old;
    }

    public static void Color(ConsoleColor color, string text)
    {
        ConsoleColor old = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.WriteLine(text);
        Console.ForegroundColor = old;
    }

    public static bool Ask(string question, bool defaultYes)
    {
        Console.Write(question + (defaultYes ? " [Y/n] " : " [y/N] "));
        string? answer = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(answer))
        {
            return defaultYes;
        }

        answer = answer.Trim().ToLowerInvariant();
        return answer is "y" or "yes" or "д" or "да";
    }

    public static void Help()
    {
        Line("Nexus Studio setup - installs everything the engine needs to build.");
        Line();
        Line("Usage: setup [command] [--platform windows,android,web,engine|all] [options]");
        Line();
        Line("Commands:");
        Line("  install    (default) check, show the plan, download and install what is missing");
        Line("  check      show what is installed and what is missing; changes nothing");
        Line("  licenses   show the licenses of the tools that will be installed");
        Line("  env        write .nexus/toolchain.props and .nexus/toolchain.env.json");
        Line("  help       this text");
        Line();
        Line("Options:");
        Line("  -p, --platform     platforms to prepare (default: from toolchain.json)");
        Line("  -y, --yes          do not ask before downloading");
        Line("  --accept-licenses  accept the Android SDK license without a prompt");
        Line("  --json             machine-readable output for 'check'");
        Line();
        Line("Exit codes: 0 ok, 1 failed, 2 bad arguments, 3 something is missing, 4 needs a person.");
        Line("Everything goes to a per-user folder; nothing needs administrator rights except MSVC.");
    }
}
