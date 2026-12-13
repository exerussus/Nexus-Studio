using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>
/// Hot reload during development: watches Assets/ of a project folder; a changed style sheet is compiled again and
/// every tree is restyled, a changed layout rebuilds the views built from it (<see cref="AppViews.ReloadLayout"/>).
/// The watcher runs on its own thread and only records paths and wakes the loop; <see cref="Apply"/> does the work
/// on the main thread. The assets must be read from the same folder (a <see cref="DirectoryAssetSource"/> or
/// equivalent), not from a copy. Meant for development builds: nothing references it in a shipped app.
/// </summary>
public sealed class AppHotReload : IDisposable
{
    private readonly string root;
    private readonly UiAssets assets;
    private readonly AppViews views;
    private readonly Action? wake;
    private readonly FileSystemWatcher? watcher;
    private readonly object gate = new();
    private HashSet<string> changed = new(StringComparer.Ordinal);
    private HashSet<string> taken = new(StringComparer.Ordinal);
    private volatile bool pending;
    private long lastEvent;

    /// <summary>An editor writes a file in several steps: changes are applied once the folder is quiet this long.</summary>
    public const double QuietSeconds = 0.1;

    /// <summary>When <see cref="Apply"/> has work again (the quiet time after a change), or +inf.</summary>
    public double NextWake { get; private set; } = double.PositiveInfinity;

    /// <summary>What the last <see cref="Apply"/> reloaded, for the log.</summary>
    public readonly List<string> Log = new();

    /// <param name="projectDir">Folder with Assets/ (the source, not the copy next to the executable).</param>
    /// <param name="wake">Wakes the app loop from the watcher's thread (AppFrame.WakeFromAnyThread).</param>
    public AppHotReload(string projectDir, UiAssets assets, AppViews views, Action? wake)
    {
        root = Path.GetFullPath(projectDir);
        this.assets = assets;
        this.views = views;
        this.wake = wake;
        string dir = Path.Combine(root, "Assets");
        if (!Directory.Exists(dir))
        {
            return;
        }

        watcher = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        watcher.Changed += OnFile;
        watcher.Created += OnFile;
        watcher.Renamed += (_, e) => Record(e.FullPath);
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>The folder is watched (it exists on this machine).</summary>
    public bool Active => watcher != null;

    private void OnFile(object sender, FileSystemEventArgs e) => Record(e.FullPath);

    private void Record(string full)
    {
        string ext = Path.GetExtension(full).ToLowerInvariant();
        if (ext is not (".uss" or ".tss" or ".uxml"))
        {
            return;
        }

        string path = Path.GetRelativePath(root, full).Replace('\\', '/');
        lock (gate)
        {
            changed.Add(path);
            lastEvent = Stopwatch.GetTimestamp();
        }

        pending = true;
        wake?.Invoke();
    }

    /// <summary>
    /// Reloads what changed since the last call, once the folder has been quiet for <see cref="QuietSeconds"/>;
    /// returns how many files. Call once per update with the app's clock (cheap when nothing changed) and wake at
    /// <see cref="NextWake"/>.
    /// </summary>
    public int Apply(double now)
    {
        NextWake = double.PositiveInfinity;
        if (!pending)
        {
            return 0;
        }

        lock (gate)
        {
            double quiet = Stopwatch.GetElapsedTime(lastEvent).TotalSeconds;
            if (quiet < QuietSeconds)
            {
                NextWake = now + (QuietSeconds - quiet);
                return 0;
            }

            (changed, taken) = (taken, changed);
            pending = false;
        }

        Log.Clear();
        bool restyle = false;
        foreach (string path in taken)
        {
            UiReload done;
            try
            {
                done = assets.Reload(path);
            }
            catch (IOException)
            {
                // still being written: try again after the next quiet time
                Record(Path.Combine(root, path));
                continue;
            }

            switch (done)
            {
                case UiReload.Sheet:
                    restyle = true;
                    Log.Add("reloaded " + path);
                    break;
                case UiReload.Document:
                    Log.Add("reloaded " + path + ": " + views.ReloadLayout(path) + " views rebuilt");
                    break;
            }
        }

        int count = taken.Count;
        taken.Clear();
        if (restyle)
        {
            views.Tree.RestyleAll();
        }

        return count;
    }

    public void Dispose() => watcher?.Dispose();
}
