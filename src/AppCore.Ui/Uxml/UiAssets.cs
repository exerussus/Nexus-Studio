using System;
using System.Collections.Generic;
using System.IO;

namespace NexusStudio.AppCore.Ui;

/// <summary>Where UI asset text comes from during development (a project folder, memory, a pack builder).</summary>
public interface IUiAssetSource
{
    bool TryReadText(string path, out string text);
}

/// <summary>Reads project paths (Assets/...) from a folder on disk.</summary>
public sealed class DirectoryAssetSource : IUiAssetSource
{
    public string Root { get; }

    public DirectoryAssetSource(string root)
    {
        Root = root;
    }

    public bool TryReadText(string path, out string text)
    {
        string full = System.IO.Path.Combine(Root, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
        if (File.Exists(full))
        {
            text = File.ReadAllText(full);
            return true;
        }

        text = string.Empty;
        return false;
    }
}

public sealed class MemoryAssetSource : IUiAssetSource
{
    private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);

    public MemoryAssetSource Add(string path, string text)
    {
        files[UiPaths.Normalize(path)] = text;
        return this;
    }

    public bool TryReadText(string path, out string text) => files.TryGetValue(path, out text!);
}

/// <summary>
/// Compiled UI assets by project path: style sheets (with their @imports resolved) and UXML documents.
/// Text is compiled on first use when a source is given; a pack (<see cref="UiPack"/>) fills it with
/// compiled assets so a shipped build never parses text.
/// </summary>
public sealed class UiAssets
{
    private readonly IUiAssetSource? source;
    private readonly Dictionary<string, UiStyleSheet> sheets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UxmlAsset> documents = new(StringComparer.Ordinal);
    private readonly HashSet<string> loading = new(StringComparer.Ordinal);
    private readonly List<string> problems = new();

    /// <summary>What unity-theme://default resolves to; the look of built-in controls goes here.</summary>
    public UiStyleSheet DefaultTheme { get; }

    public IReadOnlyList<string> Problems => problems;

    public IEnumerable<UiStyleSheet> Sheets => sheets.Values;

    public IEnumerable<UxmlAsset> Documents => documents.Values;

    public UiAssets(IUiAssetSource? source = null)
    {
        this.source = source;
        DefaultTheme = UssParser.Parse(string.Empty, UiPaths.DefaultTheme);
        DefaultTheme.Tier = SheetTier.Builtin;
    }

    public UiStyleSheet? LoadSheet(string path)
    {
        path = path.StartsWith("unity-theme://", StringComparison.Ordinal) ? path : UiPaths.Normalize(path);
        if (path == UiPaths.DefaultTheme)
        {
            return DefaultTheme;
        }

        if (sheets.TryGetValue(path, out UiStyleSheet? sheet))
        {
            return sheet;
        }

        if (source == null || !source.TryReadText(path, out string text))
        {
            problems.Add("missing style sheet: " + path);
            return null;
        }

        sheet = UssParser.Parse(text, path);
        if (path.EndsWith(".tss", StringComparison.OrdinalIgnoreCase))
        {
            sheet.Tier = SheetTier.Theme;
        }

        Add(sheet);
        return sheet;
    }

    public UxmlAsset? LoadUxml(string path)
    {
        path = UiPaths.Normalize(path);
        if (documents.TryGetValue(path, out UxmlAsset? asset))
        {
            return asset;
        }

        if (source == null || !source.TryReadText(path, out string text))
        {
            problems.Add("missing UXML: " + path);
            return null;
        }

        asset = UxmlCompiler.Compile(text, path);
        documents[path] = asset;
        return asset;
    }

    /// <summary>Adds a compiled sheet and resolves its imports (loading them if needed).</summary>
    public void Add(UiStyleSheet sheet)
    {
        sheets[sheet.Path] = sheet;
        if (!loading.Add(sheet.Path))
        {
            return;
        }

        try
        {
            sheet.ImportedSheets.Clear();
            foreach (string import in sheet.Imports)
            {
                string target = UiPaths.Resolve(sheet.Path, import);
                if (loading.Contains(target))
                {
                    problems.Add("import cycle: " + sheet.Path + " -> " + target);
                    continue;
                }

                UiStyleSheet? imported = LoadSheet(target);
                if (imported != null)
                {
                    sheet.ImportedSheets.Add(imported);
                }
            }
        }
        finally
        {
            loading.Remove(sheet.Path);
        }
    }

    public void Add(UxmlAsset asset) => documents[asset.Path] = asset;

    /// <summary>Adds several compiled sheets, then resolves their imports (they may refer to each other).</summary>
    public void AddRange(IEnumerable<UiStyleSheet> compiled)
    {
        var list = new List<UiStyleSheet>(compiled);
        foreach (UiStyleSheet s in list)
        {
            sheets[s.Path] = s;
        }

        foreach (UiStyleSheet s in list)
        {
            Add(s);
        }
    }

    /// <summary>Forgets a compiled asset so the next load reads it again (hot reload).</summary>
    public void Invalidate(string path)
    {
        path = UiPaths.Normalize(path);
        sheets.Remove(path);
        documents.Remove(path);
    }
}
