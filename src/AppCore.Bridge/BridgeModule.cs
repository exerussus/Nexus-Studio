using NexusStudio.AppCore.App;

namespace NexusStudio.AppCore.Bridge;

/// <summary>The game bridge as a module of <see cref="AppRunner"/>: opened once, pointed at each run's screens.</summary>
public static unsafe class BridgeModule
{
    private static string app = "app";

    /// <summary>The module; <paramref name="name"/> is how the host lists the game.</summary>
    public static AppModule Create(string name)
    {
        app = name;
        return new AppModule
        {
            Name = "bridge",
            Start = &Start,
            Setup = &Setup,
            Update = &Update,
            AfterFrame = &GameBridge.AfterFrame,
            Stop = &GameBridge.Stop,
        };
    }

    private static void Start() => GameBridge.Start(app);

    private static void Setup()
    {
        GameBridge.Target.Surface = AppRunner.Surface;
        GameBridge.Target.Views = AppRunner.Views;
        GameBridge.Target.Boot = AppRunner.Boot;
    }

    private static double Update()
    {
        GameBridge.Update();
        return GameBridge.NextWake;
    }
}
