using System.Runtime.InteropServices;

namespace NexusStudio.AppDemo;

public static class Program
{
    public static int Main() => DemoApp.Run();

    /// <summary>Android: the engine's activity loads libmain.so and calls SDL_main on its own thread.</summary>
    [UnmanagedCallersOnly(EntryPoint = "SDL_main")]
    public static int SdlMain(int argc, nint argv) => DemoApp.Run();
}
