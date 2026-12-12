using System.Runtime.InteropServices;

namespace NexusStudio.UiGallery;

public static class Program
{
    public static int Main() => GalleryApp.Run();

    /// <summary>Android: SDLActivity loads libmain.so and calls SDL_main on its own thread.</summary>
    [UnmanagedCallersOnly(EntryPoint = "SDL_main")]
    public static int SdlMain(int argc, nint argv) => GalleryApp.Run();
}
