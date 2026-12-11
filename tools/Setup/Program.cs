using System;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        bool wizard = args.Length == 0 && Tui.CanRun;
        int code;
        try
        {
            code = wizard ? await Wizard.Run(Manifest.Load()).ConfigureAwait(false) : await Run(args).ConfigureAwait(false);
        }
        catch (SetupException e)
        {
            Out.Error(e.Message);
            code = e.Code;
        }
        catch (Exception e)
        {
            Out.Error(e.ToString());
            code = ExitCodes.Failed;
        }

        if (wizard)
        {
            // окно, открытое двойным щелчком, не должно закрыться раньше, чем человек прочтёт итог
            Tui.Pause();
        }

        return code;
    }

    private static async Task<int> Run(string[] args)
    {
        Options opts = Options.Parse(args);
        if (opts.Command == "help")
        {
            Out.Help();
            return ExitCodes.Ok;
        }

        Manifest manifest = Manifest.Load();
        Layout.Init(manifest);

        return opts.Command switch
        {
            "check" => Commands.Check(manifest, opts),
            "install" => await Commands.Install(manifest, opts).ConfigureAwait(false),
            "licenses" => Commands.Licenses(manifest, opts),
            "env" => Commands.Env(manifest),
            _ => throw new SetupException(ExitCodes.BadArgs, $"Unknown command '{opts.Command}'. Run 'setup help'."),
        };
    }
}

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int BadArgs = 2;
    public const int Missing = 3;
    public const int NeedsUser = 4;
}

internal sealed class SetupException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
