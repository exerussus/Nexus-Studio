using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.App;

/// <summary>
/// Hot reload as a module: watches <see cref="AppSpec.HotReloadDir"/> and shows saved changes of layouts and styles
/// while the app runs. A module, not part of the runner, so an app without it does not carry the file watcher.
/// </summary>
public static unsafe class HotReloadModule
{
    private static AppHotReload? reload;

    public static AppModule Create() => new()
    {
        Name = "hotreload",
        Setup = &Setup,
        Teardown = &Teardown,
        Update = &Update,
    };

    private static void Setup()
    {
        string? dir = AppRunner.Spec.HotReloadDir;
        if (dir == null)
        {
            return;
        }

        reload = new AppHotReload(dir, AppRunner.Assets, AppRunner.Views, AppFrame.WakeFromAnyThread);
        NxUtil.Log(AppRunner.Spec.Name + ": hot reload " + (reload.Active ? "watches " + dir : "has no Assets/ in " + dir));
    }

    private static void Teardown()
    {
        reload?.Dispose();
        reload = null;
    }

    private static double Update()
    {
        if (reload == null)
        {
            return double.PositiveInfinity;
        }

        if (reload.Apply(AppFrame.Now) > 0)
        {
            foreach (string line in reload.Log)
            {
                NxUtil.Log(AppRunner.Spec.Name + ": " + line);
            }
        }

        return reload.NextWake;
    }
}
