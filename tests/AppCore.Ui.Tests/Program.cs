using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>Minimal runner: each test is a named action; a failure is an exception. Exit code = failures.</summary>
internal static class Program
{
    private static readonly List<(string Name, Action Body)> Tests = new();

    public static void Add(string name, Action body) => Tests.Add((name, body));

    private static int Main(string[] args)
    {
        string? filter = args.Length > 0 ? args[0] : null;
        LayoutTests.Register();
        LayoutOracle.Register();
        StyleTests.Register();
        UxmlTests.Register();
        RenderTests.Register();
        LoopTests.Register();
        InputTests.Register();
        InputTests.RegisterLists();
        TransitionTests.Register();
        MotionTests.Register();
        TextureTests.Register();
        ViewsTests.Register();
        ViewsTests.RegisterNavigation();
        ViewsTests.RegisterReload();
        ViewsTests.RegisterWatcher();
        ViewsTests.RegisterScreens();
        CommandsTests.Register();
        AudioTests.Register();

        int failed = 0, ran = 0;
        foreach ((string name, Action body) in Tests)
        {
            if (filter != null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ran++;
            try
            {
                body();
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {e.Message}");
            }
        }

        Console.WriteLine($"{ran - failed}/{ran} passed");
        return failed;
    }
}

internal sealed class AssertException(string message) : Exception(message);

internal static class Assert
{
    public static void Near(float expected, float actual, string what, float tolerance = 0.05f)
    {
        if (float.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new AssertException($"{what}: expected {expected}, got {actual}");
        }
    }

    public static void True(bool condition, string what)
    {
        if (!condition)
        {
            throw new AssertException(what);
        }
    }
}
