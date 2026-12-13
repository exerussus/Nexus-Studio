using System;

namespace NexusStudio.AppCore.Views;

public enum BootStepResult : byte
{
    /// <summary>The step is over; the next one starts at the next update.</summary>
    Done = 0,
    /// <summary>Not yet: the step is called again at the next update (set <see cref="BootContext.Progress"/>).</summary>
    Running = 1,
    /// <summary>The boot cannot go on: the critical screen shows <see cref="BootContext.Error"/>.</summary>
    Failed = 2,
}

public enum BootState : byte
{
    Idle = 0,
    Running = 1,
    Ready = 2,
    Failed = 3,
}

/// <summary>What a boot step sees and reports.</summary>
public struct BootContext
{
    /// <summary>App time of this call.</summary>
    public double Now;
    /// <summary>How many times this step was called before (0 on the first call).</summary>
    public int Call;
    /// <summary>The step's own progress, 0..1 (the screen shows the whole boot's).</summary>
    public float Progress;
    /// <summary>Text for the loading screen; null keeps the step's name.</summary>
    public string? Status;
    /// <summary>With <see cref="BootStepResult.Failed"/>: the message for the user, and details (an exception).</summary>
    public string? Error, Details;
}

/// <summary>
/// The boot of an app: steps run one after another under the loading screen, each polled once per update until it
/// says it is done (no threads, no async: a long job is split by the step itself or runs elsewhere and is polled).
/// After the last step the loading screen goes down and the start page is shown. A step that fails, or throws,
/// puts up the critical screen. The steps are function pointers; the boot allocates nothing per update.
/// </summary>
public sealed unsafe class AppBoot
{
    private readonly AppViews views;
    private string[] names = new string[8];
    private delegate*<ref BootContext, BootStepResult>[] steps = new delegate*<ref BootContext, BootStepResult>[8];
    private int count, current, call;
    private bool covered;
    private BootContext ctx;

    public AppBoot(AppViews views) => this.views = views;

    public BootState State { get; private set; }

    public int StepCount => count;

    /// <summary>The step running now (or the one that failed).</summary>
    public int CurrentStep => current;

    public string StepName(int step) => names[step];

    /// <summary>The whole boot's progress, 0..1.</summary>
    public float Progress => count == 0 ? 1 : Math.Clamp((current + (State == BootState.Ready ? 0 : ctx.Progress)) / count, 0, 1);

    /// <summary>The message and details of the failure, when <see cref="State"/> is <see cref="BootState.Failed"/>.</summary>
    public string? Error => State == BootState.Failed ? ctx.Error : null;

    public string? ErrorDetails => State == BootState.Failed ? ctx.Details : null;

    /// <summary>When <see cref="Update"/> must run again: at once while booting.</summary>
    public double NextWake => State == BootState.Running ? ctx.Now : double.PositiveInfinity;

    public void Add(string name, delegate*<ref BootContext, BootStepResult> step)
    {
        if (count == steps.Length)
        {
            Array.Resize(ref names, count * 2);
            var grown = new delegate*<ref BootContext, BootStepResult>[count * 2];
            for (int i = 0; i < count; i++)
            {
                grown[i] = steps[i];
            }

            steps = grown;
        }

        names[count] = name;
        steps[count++] = step;
    }

    /// <summary>Puts up the loading screen; the first step runs once it has been drawn.</summary>
    public void Start()
    {
        current = call = 0;
        ctx = default;
        covered = false;
        State = BootState.Running;
        views.SetLoadingProgress(0);
        views.SetLoadingStatus(count > 0 ? names[0] : null);
        views.ShowLoadingScreen();
    }

    /// <summary>Runs the current step once. Call every update while <see cref="State"/> is Running.</summary>
    public void Update(double now)
    {
        ctx.Now = now;
        if (State != BootState.Running)
        {
            return;
        }

        // the screen is on the display before any work (the host clears Tree.Changed when it draws)
        if (!covered)
        {
            covered = !views.Tree.Changed;
            if (!covered)
            {
                return;
            }
        }

        if (current < count)
        {
            ctx.Call = call++;
            BootStepResult result;
            try
            {
                result = steps[current](ref ctx);
            }
            catch (Exception e)
            {
                ctx.Error = e.Message;
                ctx.Details = e.ToString();
                result = BootStepResult.Failed;
            }

            if (result == BootStepResult.Failed)
            {
                State = BootState.Failed;
                views.HideLoadingScreen();
                views.ShowCritical(ctx.Error ?? names[current] + " failed", ctx.Details);
                return;
            }

            if (result == BootStepResult.Done)
            {
                current++;
                call = 0;
                ctx.Progress = 0;
                ctx.Status = null;
            }

            views.SetLoadingProgress(Progress);
            views.SetLoadingStatus(current < count ? ctx.Status ?? names[current] : null);
            if (current < count)
            {
                return;
            }
        }

        State = BootState.Ready;
        views.SetLoadingProgress(-1);
        views.SetLoadingStatus(null);
        views.HideLoadingScreen();
        views.Start();
    }
}
