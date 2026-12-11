using System;
using System.Collections.Generic;

namespace NexusStudio.Setup;

internal sealed class Options
{
    public string Command { get; private set; } = "install";
    public List<string> Platforms { get; } = new();
    public bool Yes { get; private set; }
    public bool AcceptLicenses { get; private set; }
    public bool Json { get; private set; }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        bool commandSet = false;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "-h":
                case "--help":
                    o.Command = "help";
                    commandSet = true;
                    break;
                case "-y":
                case "--yes":
                    o.Yes = true;
                    break;
                case "--accept-licenses":
                    o.AcceptLicenses = true;
                    break;
                case "--json":
                    o.Json = true;
                    break;
                case "-p":
                case "--platform":
                    if (i + 1 >= args.Length)
                    {
                        throw new SetupException(ExitCodes.BadArgs, "--platform needs a value: windows, android, web, engine or all.");
                    }

                    foreach (string p in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        o.Platforms.Add(p.ToLowerInvariant());
                    }

                    break;
                default:
                    if (a.StartsWith('-') || commandSet)
                    {
                        throw new SetupException(ExitCodes.BadArgs, $"Unknown argument '{a}'. Run 'setup help'.");
                    }

                    o.Command = a.ToLowerInvariant();
                    commandSet = true;
                    break;
            }
        }

        return o;
    }
}
