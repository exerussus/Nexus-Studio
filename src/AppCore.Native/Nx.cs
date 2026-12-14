using System.Numerics;
using System.Runtime.InteropServices;

namespace NexusStudio.AppCore.Native;

/// <summary>Event kinds of <see cref="NxEvent.Type"/> (mirror of NX_EV_* in nx_core.h).</summary>
public static class NxEventType
{
    public const uint Quit = 1;
    public const uint Resize = 2;
    public const uint MouseMove = 3;
    public const uint MouseDown = 4;
    public const uint MouseUp = 5;
    public const uint KeyDown = 6;
    public const uint KeyUp = 7;
    public const uint TextInput = 8;
    public const uint TextEditing = 9;
    public const uint Suspend = 10;
    public const uint Resume = 11;
    public const uint Exposed = 12;
    public const uint Wake = 13;
    public const uint FocusGained = 14;
    public const uint FocusLost = 15;
    public const uint MouseWheel = 16;
    public const uint MouseLeave = 17;
    /// <summary>A finger of a touch screen (every one; the first also moves the pointer): Button = its slot 0..9.</summary>
    public const uint FingerDown = 18;
    public const uint FingerMove = 19;
    public const uint FingerUp = 20;
}

/// <summary>Bits of <see cref="NxEvent.Mods"/> for mouse events (mirror of NX_POINTER_*).</summary>
public static class NxPointer
{
    /// <summary>The event comes from a finger, not a mouse.</summary>
    public const uint Touch = 1;
}

/// <summary>Flags of <see cref="NxDesc.Flags"/> (mirror of NX_INIT_*).</summary>
public static class NxInit
{
    /// <summary>Android: keep the app thread running while paused (SDL blocks it by default).</summary>
    public const uint RunWhilePaused = 1;
    /// <summary>Windows (D3D11): draw into a texture of exactly Width x Height pixels, no visible window (snapshots).</summary>
    public const uint Offscreen = 2;
}

/// <summary>Graphics backends (mirror of NX_BACKEND_*).</summary>
public static class NxBackend
{
    public const int Unknown = 0;
    public const int D3D11 = 1;
    public const int Gles3 = 2;
    public const int GlCore = 3;
}

/// <summary>SDL key codes the engine reacts to.</summary>
public static class NxCursor
{
    public const int Visible = 0;
    public const int Hidden = 1;
    /// <summary>Hidden and kept in the window; the mouse reports relative motion.</summary>
    public const int Locked = 2;
}

public static class NxKey
{
    public const int Backspace = 0x08;
    public const int Tab = 0x09;
    public const int Return = 0x0D;
    public const int Escape = 0x1B;
    public const int AcBack = 0x4000011A;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NxEvent
{
    public uint Type;
    public int Key;
    public uint Mods;
    public int Button;
    public float X;
    public float Y;
    public int EditStart;
    public int EditLength;
    public fixed byte Text[32];
    /// <summary>Mouse wheel: scroll amount, positive = right / away from the user.</summary>
    public float WheelX;
    public float WheelY;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NxDesc
{
    public byte* Title;
    public int Width;
    public int Height;
    public int Vsync;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct NxInfo
{
    public int Width;
    public int Height;
    public float PixelDensity;
    public float UiScale;
    public int Backend;
    public int Pad;
    /// <summary>Insets covered by a notch, rounded corners or system bars, framebuffer pixels.</summary>
    public float SafeLeft, SafeTop, SafeRight, SafeBottom;
}

/// <summary>A texture as the GPU holds it (<see cref="Nx.TextureGetInfo"/>).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct NxTextureInfo
{
    public int Width;
    public int Height;
    /// <summary><see cref="NxTextureFormat"/> as uploaded (an ASTC texture unpacked on a device without ASTC: RGBA8).</summary>
    public int Format;
    public int Mips;
    /// <summary>Video memory of every level.</summary>
    public long Bytes;
}

/// <summary>Formats of textures the texture import step makes (nx_core.h NX_TEXFMT_*).</summary>
public static class NxTextureFormat
{
    public const int Rgba8 = 1, Bc1 = 2, Bc3 = 3, Bc7 = 4, Astc4x4 = 16, Astc5x5 = 17, Astc6x6 = 18, Astc8x8 = 19;

    public static string Name(int format) => format switch
    {
        Rgba8 => "RGBA32",
        Bc1 => "BC1",
        Bc3 => "BC3",
        Bc7 => "BC7",
        Astc4x4 => "ASTC 4x4",
        Astc5x5 => "ASTC 5x5",
        Astc6x6 => "ASTC 6x6",
        Astc8x8 => "ASTC 8x8",
        _ => "?",
    };
}

/// <summary>UI quad kinds (<see cref="NxUiQuad.Kind"/>).</summary>
public static class NxQuadKind
{
    public const float Box = 0;
    public const float Glyph = 1;
    public const float Image = 2;
}

/// <summary>
/// One UI quad, 144 bytes (mirror of nx_ui_quad). A rectangle in its own space placed on screen by
/// screen = (M00*x + M01*y + Tx, M10*x + M11*y + Ty) / (Px*x + Py*y + 1). Colours are RGBA8 with red in the lowest byte.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NxUiQuad
{
    public float X, Y, W, H;
    public float U0, V0, U1, V1;
    /// <summary>Top-left, top-right, bottom-right, bottom-left (glyphs: [0] is extra weight in pixels).</summary>
    public fixed float Radius[4];
    /// <summary>Left, top, right, bottom.</summary>
    public fixed float Border[4];
    public float M00, M01, M10, M11;
    public float Tx, Ty, Kind, Aux;
    public uint Fill;
    /// <summary>Left, top, right, bottom (glyphs: [0] is the outline colour).</summary>
    public fixed uint BorderColor[4];
    public float RangeX, RangeY;
    public float Soft;
    /// <summary>
    /// Perspective (the projective row of the transform): screen = (M·p + T) / (Px*x + Py*y + 1); 0, 0 = affine.
    /// </summary>
    public float Px, Py;
    private float pad0, pad1;
}

/// <summary>Quads drawn with one texture and one scissor rectangle (mirror of nx_ui_batch).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct NxUiBatch
{
    public int First, Count;
    public uint Texture;
    public int ClipX, ClipY, ClipW, ClipH;
    public int Pad;
}

[StructLayout(LayoutKind.Sequential)]
public struct NxMeshDraw
{
    public uint Mesh;
    public uint Pad0, Pad1, Pad2;
    public Matrix4x4 Mvp;
    public Matrix4x4 Model;
    public Vector4 Color;
    public Vector4 Light;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NxFrameDesc
{
    public Vector4 Clear;
    public NxMeshDraw* Meshes;
    public NxUiQuad* Quads;
    public NxUiBatch* Batches;
    public int MeshCount;
    public int QuadCount;
    public int BatchCount;
    public int Pad;
}

/// <summary>The native core (nx_core). Linked statically: every call is a direct call.</summary>
public static unsafe partial class Nx
{
    private const string Lib = "nx_core";

    [LibraryImport(Lib, EntryPoint = "nx_init")]
    public static partial int Init(NxDesc* desc);

    [LibraryImport(Lib, EntryPoint = "nx_shutdown")]
    public static partial void Shutdown();

    [LibraryImport(Lib, EntryPoint = "nx_poll")]
    public static partial int Poll(NxEvent* events, int max);

    /// <summary>Sleeps until an event arrives or the timeout passes (-1 = none, 0 = do not sleep), then fills events.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_wait")]
    public static partial int Wait(NxEvent* events, int max, int timeoutMs);

    /// <summary>Wakes <see cref="Wait"/> with a Wake event; safe from any thread.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_wake")]
    public static partial void Wake();

    public const int WindowWindowed = 0, WindowFullscreen = 1, WindowBorderless = 2;

    /// <summary>Windowed (width × height), exclusive fullscreen or borderless over the display; desktop only.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_set_window_mode")]
    public static partial void SetWindowMode(int mode, int width, int height);

    public const int ColorSpaceGamma = 0, ColorSpaceLinear = 1;

    /// <summary>
    /// Colour space of the drawing: gamma (default) or linear — colours decoded to linear light, colour textures loaded
    /// from then on sRGB, the frame blended in linear light and encoded to sRGB on the way to the screen (as a Unity
    /// project in the Linear colour space). 0 on success; 2 when the device has no fitting target.
    /// </summary>
    [LibraryImport(Lib, EntryPoint = "nx_set_color_space")]
    public static partial int SetColorSpace(int space);

    [LibraryImport(Lib, EntryPoint = "nx_set_vsync")]
    public static partial void SetVsync(int vsync);

    [LibraryImport(Lib, EntryPoint = "nx_get_info")]
    public static partial void GetInfo(NxInfo* info);

    [LibraryImport(Lib, EntryPoint = "nx_frame")]
    public static partial void Frame(NxFrameDesc* frame);

    [LibraryImport(Lib, EntryPoint = "nx_time")]
    public static partial double Time();

    [LibraryImport(Lib, EntryPoint = "nx_texture_create")]
    public static partial uint TextureCreate(int width, int height, void* rgba);

    [LibraryImport(Lib, EntryPoint = "nx_texture_load")]
    public static partial uint TextureLoad(void* data, nuint size, int* width, int* height);

    /// <summary>Keep the channels as stored, no premultiplied alpha (data textures: MSDF font atlases).</summary>
    public const uint TextureStraight = 1;

    /// <summary>As <see cref="TextureLoad"/>, with flags (<see cref="TextureStraight"/>).</summary>
    [LibraryImport(Lib, EntryPoint = "nx_texture_load_ex")]
    public static partial uint TextureLoadEx(void* data, nuint size, int* width, int* height, uint flags);

    /// <summary>Frees a texture; its id may be reused. 0 (the white pixel) stays.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_texture_destroy")]
    public static partial void TextureDestroy(uint id);

    /// <summary>Textures alive, the white pixel included (leak checks).</summary>
    [LibraryImport(Lib, EntryPoint = "nx_texture_live")]
    public static partial int TextureLive();

    /// <summary>A texture's size, format, levels and video memory; 0 for a free or unknown id.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_texture_get_info")]
    public static partial int TextureGetInfo(uint id, NxTextureInfo* info);

    /// <summary>1 when the device samples the <see cref="NxTextureFormat"/> as is (an ASTC texture is unpacked otherwise).</summary>
    [LibraryImport(Lib, EntryPoint = "nx_texture_format_supported")]
    public static partial int TextureFormatSupported(int format);

    /// <summary>Pointer mode: <see cref="NxCursor"/>. Does nothing on Android.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_cursor")]
    public static partial void Cursor(int mode);

    [LibraryImport(Lib, EntryPoint = "nx_mesh_create")]
    public static partial uint MeshCreate(float* vertices, int vertexCount, ushort* indices, int indexCount);

    [LibraryImport(Lib, EntryPoint = "nx_load_file")]
    public static partial void* LoadFile(byte* path, nuint* size);

    /// <summary>The app's own data folder (SDL_GetPrefPath), UTF-8 into <paramref name="out"/>; returns its length, 0 = none.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_data_dir")]
    public static partial int DataDir(byte* org, byte* app, byte* @out, int capacity);

    [LibraryImport(Lib, EntryPoint = "nx_free")]
    public static partial void Free(void* ptr);

    [LibraryImport(Lib, EntryPoint = "nx_text_input")]
    public static partial void TextInput(int enable, float x, float y, float w, float h);

    /// <summary>Clipboard as UTF-8: copies up to cap-1 bytes and a zero, returns the full length.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_clipboard_get")]
    public static partial int ClipboardGet(byte* buffer, int cap);

    [LibraryImport(Lib, EntryPoint = "nx_clipboard_set")]
    public static partial void ClipboardSet(byte* utf8);

    [LibraryImport(Lib, EntryPoint = "nx_log")]
    public static partial void Log(byte* message);

    /// <summary>Reads the next frame drawn into memory; <see cref="CaptureTake"/> gives it once it is ready.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_capture_request")]
    public static partial void CaptureRequest();

    /// <summary>The frame asked for: RGBA, top row first, freed with <see cref="Free"/>; null until it is ready.</summary>
    [LibraryImport(Lib, EntryPoint = "nx_capture_take")]
    public static partial void* CaptureTake(int* width, int* height);

    [LibraryImport(Lib, EntryPoint = "nx_capture")]
    public static partial int Capture(byte* path);
}
