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
public sealed unsafe class AppImages(string dir = "") : IUiImages
{
    private readonly Dictionary<int, UiImage> cache = new();

    public bool TryGet(int path, out UiImage image)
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
        else
        {
            NxUtil.Log("image not found: " + UiNames.Get(path));
        }

        cache[path] = image;
        return image.Texture != 0;
    }
}
