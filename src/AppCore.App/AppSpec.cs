using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.App;

/// <summary>
/// What an app is, for <see cref="AppRunner.Run"/>. Fields left empty fall back to <c>Assets/App/app.json</c> ("ui")
/// and then to the runner's defaults.
/// </summary>
public unsafe struct AppSpec
{
    /// <summary>Prefix of the app's log lines; also the window title unless <see cref="Title"/> is set.</summary>
    public string Name;
    public string? Title;
    /// <summary>Window size on a desktop (a phone-shaped window for a phone app); ignored on Android.</summary>
    public int Width, Height;
    public FrameMode Mode;
    public bool Vsync;
    /// <summary>Folder the app's files are read from; "" = shipped with the app (next to the exe, APK assets).</summary>
    public string Dir;
    /// <summary>Sources to read the screens from instead of <see cref="Dir"/> (with <see cref="HotReloadModule"/> they reload on change); null = Dir.</summary>
    public string? HotReloadDir;
    /// <summary>Layout units across the screen; 0 = app.json, then 390.</summary>
    public float ReferenceWidth;
    /// <summary>Theme (.tss) project path; null = app.json, then the engine's built-in theme.</summary>
    public string? Theme;
    /// <summary>Elements the layouts use; null = made from app.json's "ui" (layers, stand-ins).</summary>
    public UiElementRegistry? Registry;
    /// <summary>Type name of the root element; null = app.json's "rootType".</summary>
    public string? RootType;
    /// <summary>More fragment host types, besides app.json's.</summary>
    public string[]? HostTypes;
    /// <summary>Elements the tree is made for (it grows past them).</summary>
    public int TreeCapacity;
    /// <summary>Font atlas (msdf-atlas-gen JSON + raw RGBA) used when the app ships no fonts.json.</summary>
    public string FallbackFontJson, FallbackFontRgba;
    public AppHooks Hooks;
    /// <summary>
    /// Steps per second of <see cref="AppHooks.Tick"/> (game logic at a fixed rate, Unity's FixedUpdate); 0 = no ticks.
    /// A tick that changes nothing on screen draws no frame.
    /// </summary>
    public float TickRate;
    /// <summary>Most ticks one update catches up when the app fell behind (the rest is dropped); 0 = 4.</summary>
    public int TickCatchUp;
    /// <summary>Modules (game bridge, sound): set up and updated with the app, in this order.</summary>
    public AppModule[]? Modules;

    public static AppSpec Default(string name) => new()
    {
        Name = name,
        Width = 1280,
        Height = 800,
        Mode = FrameMode.OnDemand,
        Vsync = System.Environment.GetEnvironmentVariable("NX_VSYNC") != "0",
        Dir = "",
        TreeCapacity = 2048,
        FallbackFontJson = "assets/font.json",
        FallbackFontRgba = "assets/font.rgba",
    };
}

/// <summary>
/// The app's code, as static functions (any may be null). A run is: Setup → (Tick… → Update → views → LateUpdate →
/// Frame)… → Teardown; a restart is Restart → Teardown → Setup in the same process.
/// </summary>
public unsafe struct AppHooks
{
    /// <summary>The run's tree and views are made: connect the views (generated <c>Views.Connect</c>), add boot steps, reset the app's state.</summary>
    public delegate*<void> Setup;
    /// <summary>The run ends (a restart or quitting): release what Setup made.</summary>
    public delegate*<void> Teardown;
    /// <summary>A restart was asked for, before Teardown: put what should survive into <see cref="AppCarryOver{T}"/>.</summary>
    public delegate*<in RestartInfo, void> Restart;
    /// <summary>A click on an element of the app's tree, before the actions of layout classes run.</summary>
    public delegate*<int, void> Click;
    /// <summary>A signal (a click on a signal button), after the views' update.</summary>
    public delegate*<in AppSignal, void> Signal;
    /// <summary>A control's value changed (toggle, slider, dropdown…).</summary>
    public delegate*<in UiValueChanged, void> Value;
    /// <summary>
    /// A fixed step of <see cref="AppSpec.TickRate"/>, given its length in seconds: zero or more times per update, before
    /// <see cref="Update"/>. Not called in the background; after it, ticking starts over (time away is not played out).
    /// </summary>
    public delegate*<double, void> Tick;
    /// <summary>Every update, before the views' update.</summary>
    public delegate*<in AppTime, void> Update;
    /// <summary>
    /// Every update, after the views' update and the events; returns when to update next (+∞ = on input only). That
    /// update draws a frame only if something changed on screen; code that draws outside the tree calls <see cref="AppFrame.Request"/>.
    /// </summary>
    public delegate*<in AppTime, double> LateUpdate;
    /// <summary>After the app's surface is drawn into the frame (a capture, more drawing).</summary>
    public delegate*<ref FrameContext, void> Frame;
    /// <summary>The system back key with nothing left to close on the start page: true = handled; false = the app quits.</summary>
    public delegate*<bool> BackAtStart;
}

/// <summary>A module that lives with the app (the game bridge, sound): its functions, any of them null.</summary>
public unsafe struct AppModule
{
    public string Name;
    /// <summary>Once, after the first run is set up.</summary>
    public delegate*<void> Start;
    /// <summary>Every run: after the app's Setup (targets point at the new tree and views).</summary>
    public delegate*<void> Setup;
    /// <summary>Every run: before the views are torn down.</summary>
    public delegate*<void> Teardown;
    /// <summary>Every update; returns when to update next (+∞ = no need); a frame follows only if something changed on screen.</summary>
    public delegate*<double> Update;
    /// <summary>After each drawn frame.</summary>
    public delegate*<void> AfterFrame;
    /// <summary>Once, when the app quits.</summary>
    public delegate*<void> Stop;
}
