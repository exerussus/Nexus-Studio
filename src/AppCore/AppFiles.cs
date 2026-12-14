using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore;

/// <summary>
/// Files an app ships with: next to the executable on a desktop, APK assets on Android (<see cref="NxUtil.LoadFile"/>),
/// or a folder given by path (a project during development).
/// </summary>
public static class AppFiles
{
    /// <summary>The file's bytes; <paramref name="dir"/> "" = shipped with the app. Null when there is no such file.</summary>
    public static byte[]? Read(string dir, string path)
    {
        if (dir.Length == 0)
        {
            return NxUtil.LoadFile(path);
        }

        string full = Path.Combine(dir, path);
        return File.Exists(full) ? File.ReadAllBytes(full) : null;
    }

    /// <summary>The compiled UI of an app, built at publish by <c>nexus-ui pack-app</c>.</summary>
    public const string UiPackPath = "app.uipack";

    /// <summary>
    /// The app's UI assets: from <see cref="UiPackPath"/> when the app ships one (nothing is parsed at run time),
    /// otherwise compiled from the text files on first use. <paramref name="packBytes"/> tells the pack's size (0 = text).
    /// </summary>
    public static UiAssets LoadUi(string dir, out int packBytes)
    {
        byte[]? pack = Read(dir, UiPackPath);
        packBytes = pack?.Length ?? 0;
        if (pack == null)
        {
            return new UiAssets(new AppAssetSource(dir));
        }

        var assets = new UiAssets();
        using var stream = new MemoryStream(pack, false);
        UiPack.Read(stream, assets);
        return assets;
    }

    public static string? ReadText(string dir, string path)
    {
        byte[]? bytes = Read(dir, path);
        return bytes == null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>An MSDF font atlas: msdf-atlas-gen JSON plus raw RGBA pixels, uploaded to a texture. Null when missing.</summary>
    public static unsafe UiFont? LoadMsdfFont(string json, string rgba, string name = "default", string dir = "")
    {
        byte[]? meta = Read(dir, json);
        byte[]? pixels = Read(dir, rgba);
        if (meta == null || pixels == null)
        {
            return null;
        }

        UiFont f = UiFont.FromMsdfJson(name, meta);
        fixed (byte* p = pixels)
        {
            f.Texture = Nx.TextureCreate((int)f.AtlasWidth, (int)f.AtlasHeight, p);
        }

        return f.Texture != 0 ? f : null;
    }

    /// <summary>The font manifest the SDK writes next to the app's files: the atlases made from the fonts its styles use.</summary>
    public const string FontsPath = "fonts.json";

    /// <summary>
    /// The app's fonts from <see cref="FontsPath"/>: <c>{ "default": "Assets/F/A.ttf", "fonts": [ { "font":
    /// "Assets/F/A.ttf", "atlas": "fonts/A.json", "image": "fonts/A.png" } ] }</c>. Each atlas (msdf-atlas-gen JSON and
    /// a PNG with its channels as stored) is registered under the font's project path, which is how styles name it.
    /// Null when the app has no manifest or no font of it loads; <paramref name="problems"/> gets what went wrong.
    /// </summary>
    public static unsafe UiFontSet? LoadFonts(string dir, List<string> problems)
    {
        byte[]? manifest = Read(dir, FontsPath);
        if (manifest == null)
        {
            return null;
        }

        string? defaultName = null;
        var entries = new List<(string Font, string Atlas, string Image)>();
        try
        {
            var r = new System.Text.Json.Utf8JsonReader(manifest);
            r.Read();
            while (r.Read() && r.TokenType == System.Text.Json.JsonTokenType.PropertyName)
            {
                string key = r.GetString()!;
                r.Read();
                if (key == "default" && r.TokenType == System.Text.Json.JsonTokenType.String)
                {
                    defaultName = r.GetString();
                }
                else if (key == "fonts" && r.TokenType == System.Text.Json.JsonTokenType.StartArray)
                {
                    while (r.Read() && r.TokenType == System.Text.Json.JsonTokenType.StartObject)
                    {
                        string font = "", atlas = "", image = "";
                        while (r.Read() && r.TokenType == System.Text.Json.JsonTokenType.PropertyName)
                        {
                            string k = r.GetString()!;
                            r.Read();
                            string v = r.TokenType == System.Text.Json.JsonTokenType.String ? r.GetString()! : "";
                            switch (k)
                            {
                                case "font": font = v; break;
                                case "atlas": atlas = v; break;
                                case "image": image = v; break;
                            }
                        }

                        entries.Add((font, atlas, image));
                    }
                }
                else
                {
                    r.Skip();
                }
            }
        }
        catch (System.Text.Json.JsonException e)
        {
            problems.Add(FontsPath + ": " + e.Message);
            return null;
        }

        UiFontSet? set = null;
        foreach ((string font, string atlas, string image) in entries)
        {
            byte[]? meta = Read(dir, atlas);
            byte[]? png = Read(dir, image);
            if (meta == null || png == null)
            {
                problems.Add(FontsPath + ": " + font + ": " + (meta == null ? atlas : image) + " not found");
                continue;
            }

            UiFont f = UiFont.FromMsdfJson(font, meta);
            int w, h;
            fixed (byte* p = png)
            {
                f.Texture = Nx.TextureLoadEx(p, (nuint)png.Length, &w, &h, Nx.TextureStraight);
            }

            if (f.Texture == 0)
            {
                problems.Add(FontsPath + ": " + font + ": " + image + " does not decode");
                continue;
            }

            if (set == null)
            {
                set = new UiFontSet(f);
            }

            set.Add(font, f);
            if (font == defaultName)
            {
                set.Default = f;
            }
        }

        return set;
    }
}

/// <summary>UI assets (UXML, USS, TSS) by project path from the app's files or a folder (see <see cref="AppFiles"/>).</summary>
public sealed class AppAssetSource(string dir = "") : IUiAssetSource
{
    public string Dir { get; } = dir;

    public bool TryReadText(string path, out string text)
    {
        string? t = AppFiles.ReadText(Dir, path);
        text = t ?? string.Empty;
        return t != null;
    }
}

/// <summary>Background images by project path: loaded and uploaded on first use, then cached (a missing one is logged once).</summary>
public sealed unsafe class AppImages(string dir = "") : IUiImages, IDisposable
{
    private readonly Dictionary<int, UiImage> cache = new();

    /// <summary>The images loaded so far: project path (or name) and texture (a missing one has texture 0).</summary>
    public void Each(Action<string, UiImage> visit)
    {
        foreach (KeyValuePair<int, UiImage> e in cache)
        {
            visit(UiNames.Get(e.Key), e.Value);
        }
    }

    /// <summary>Frees the textures (an app restarting or closing a screen set).</summary>
    public void Dispose()
    {
        foreach (UiImage image in cache.Values)
        {
            if (image.Texture != 0)
            {
                Nx.TextureDestroy(image.Texture);
            }
        }

        cache.Clear();
    }

    /// <summary>
    /// An image made from bytes (PNG, JPG…: content that is not a file of the app, such as a pack's art) under a name of
    /// the app's choosing; styles and <see cref="UiTree.SetBackgroundImage"/> then use that name. An image already
    /// under the name is replaced. False when the bytes do not decode.
    /// </summary>
    public bool Add(string name, ReadOnlySpan<byte> bytes)
    {
        int path = UiNames.Intern(name);
        if (cache.TryGetValue(path, out UiImage old) && old.Texture != 0)
        {
            Nx.TextureDestroy(old.Texture);
        }

        int w, h;
        uint tex;
        fixed (byte* p = bytes)
        {
            tex = Nx.TextureLoad(p, (nuint)bytes.Length, &w, &h);
        }

        cache[path] = new UiImage(tex, w, h);
        return tex != 0;
    }

    /// <summary>
    /// The image of a project path or name, loading it now (a missing one: false). <paramref name="quiet"/>: a missing
    /// image is not logged — for probing alternatives (art by a full id, then by a shorter key).
    /// </summary>
    public bool TryGet(string path, out UiImage image, bool quiet = false) => TryGet(UiNames.Intern(path), out image, quiet);

    public bool TryGet(int path, out UiImage image) => TryGet(path, out image, false);

    public bool TryGet(int path, out UiImage image, bool quiet)
    {
        if (cache.TryGetValue(path, out image))
        {
            return image.Texture != 0;
        }

        image = default;
        byte[]? bytes = AppFiles.Read(dir, UiPaths.Normalize(UiNames.Get(path)));
        if (bytes != null)
        {
            int w, h;
            fixed (byte* p = bytes)
            {
                uint tex = Nx.TextureLoad(p, (nuint)bytes.Length, &w, &h);
                image = new UiImage(tex, w, h);
            }
        }
        else if (!quiet)
        {
            NxUtil.Log("image not found: " + UiNames.Get(path));
        }

        cache[path] = image;
        return image.Texture != 0;
    }
}
