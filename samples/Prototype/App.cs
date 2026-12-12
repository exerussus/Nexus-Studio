using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using NexusStudio.AppCore.Native;

namespace NexusStudio.Prototype;

/// <summary>
/// The prototype scene. State lives in static fields, the frame is built from them; nothing in
/// the loop allocates (checked every frame and shown on screen).
/// Measurement mode: NX_FRAMES=n runs n frames, prints the numbers and exits;
/// NX_CAPTURE=file.bmp saves the last frame; NX_VSYNC=0 turns vsync off.
/// </summary>
internal static unsafe class App
{
    private const int Warmup = 60;

    private static readonly NxEvent[] Events = new NxEvent[64];
    private static readonly NxMeshDraw[] Meshes = new NxMeshDraw[4];
    private static readonly char[] Input = new char[256];
    private static readonly char[] Composition = new char[64];
    private static readonly char[] Scratch = new char[64];
    private static readonly char[] Line = new char[160];

    private static NxInfo info;
    private static bool running = true;
    private static float mouseX = -1, mouseY = -1;
    private static bool buttonPressed;
    private static int clicks;
    private static bool focused;
    private static int inputLen;
    private static int compositionLen;
    private static uint cube;

    // время сцены стоит, пока приложение в фоне
    private static double pausedAt = -1;
    private static double pausedTotal;
    private static double SceneTime => (pausedAt >= 0 ? pausedAt : Nx.Time()) - pausedTotal;

    // кадры и аллокации
    private static double lastTime;
    private static float frameMs;
    private static float frameMsSmooth;
    private static long allocBase;
    private static long allocLastFrame;
    private static long allocSinceWarmup;
    private static long frame;

    // замеры
    private static int maxFrames;
    private static float[] frameTimes = Array.Empty<float>();

    // поле ввода: где оно на экране в этом кадре
    private static float fieldX, fieldY, fieldW, fieldH;
    private static float buttonX, buttonY, buttonW, buttonH;
    private static float cubeX, cubeY, cubeW, cubeH;

    public static int Run()
    {
        try
        {
            return RunCore();
        }
        catch (Exception e)
        {
            NxUtil.Log("prototype: " + e);
            return 1;
        }
    }

    private static int RunCore()
    {
        long mainStart = Stopwatch.GetTimestamp();
        maxFrames = EnvInt("NX_FRAMES", 0);
        frameTimes = new float[Math.Max(maxFrames, 1)];
        string? capturePath = Environment.GetEnvironmentVariable("NX_CAPTURE");
        byte[]? capture = capturePath != null ? NxUtil.Utf8(capturePath) : null;

        NxDesc desc;
        byte[] title = NxUtil.Utf8("Nexus Studio prototype");
        fixed (byte* t = title)
        {
            desc = new NxDesc { Title = t, Width = 1280, Height = 720, Vsync = EnvInt("NX_VSYNC", 1) };
            int rc = Nx.Init(&desc);
            if (rc != 0)
            {
                NxUtil.Log("prototype: nx_init failed " + rc);
                return 2;
            }
        }

        fixed (NxInfo* p = &info)
        {
            Nx.GetInfo(p);
        }

        if (!Font.Load("assets/font.json", "assets/font.rgba"))
        {
            Nx.Shutdown();
            return 3;
        }

        cube = Cube.Create(0.7f);
        double initDone = Stopwatch.GetElapsedTime(mainStart).TotalMilliseconds;
        lastTime = Nx.Time();
        double firstFrameMs = 0;

        while (running)
        {
            PollEvents();
            Ui.Begin();
            DrawUi();
            int meshCount = BuildMeshes();
            if (frame == maxFrames - 1 && capture != null)
            {
                fixed (byte* c = capture)
                {
                    Nx.Capture(c);
                }
            }

            fixed (NxUiQuad* q = Ui.Quads)
            fixed (NxMeshDraw* m = Meshes)
            {
                // boxes ignore the texture, so the whole prototype UI is one batch on the font atlas
                var batch = new NxUiBatch { First = 0, Count = Ui.Count, Texture = Font.Texture, ClipW = -1 };
                var fd = new NxFrameDesc
                {
                    Clear = new Vector4(0.106f, 0.114f, 0.137f, 1f),
                    Meshes = m,
                    MeshCount = meshCount,
                    Quads = q,
                    QuadCount = Ui.Count,
                    Batches = &batch,
                    BatchCount = 1,
                };
                Nx.Frame(&fd);
            }

            if (frame == 0)
            {
                firstFrameMs = Stopwatch.GetElapsedTime(mainStart).TotalMilliseconds;
                NxUtil.Log($"prototype: init {initDone:F1} ms, first frame {firstFrameMs:F1} ms after Main, backend {BackendName()}");
            }

            Tick();
            if (maxFrames > 0 && frame >= maxFrames)
            {
                running = false;
            }
        }

        if (maxFrames > 0)
        {
            Report(initDone, firstFrameMs);
        }

        Nx.TextInput(0, 0, 0, 0, 0);
        Nx.Shutdown();
        return 0;
    }

    // ------------------------------------------------------------------ input

    private static void PollEvents()
    {
        fixed (NxEvent* ev = Events)
        {
            int n = Nx.Poll(ev, Events.Length);
            for (int i = 0; i < n; i++)
            {
                Handle(ref Events[i]);
            }
        }
    }

    private static void Handle(ref NxEvent e)
    {
        switch (e.Type)
        {
            case NxEventType.Quit:
                running = false;
                break;
            case NxEventType.Resize:
                fixed (NxInfo* p = &info)
                {
                    Nx.GetInfo(p);
                }

                break;
            case NxEventType.Suspend:
                if (pausedAt < 0)
                {
                    pausedAt = Nx.Time();
                }

                break;
            case NxEventType.Resume:
                if (pausedAt >= 0)
                {
                    pausedTotal += Nx.Time() - pausedAt;
                    pausedAt = -1;
                }

                lastTime = Nx.Time();
                break;
            case NxEventType.MouseMove:
                mouseX = e.X;
                mouseY = e.Y;
                break;
            case NxEventType.MouseDown when e.Button == 1:
                mouseX = e.X;
                mouseY = e.Y;
                buttonPressed = Ui.Inside(mouseX, mouseY, buttonX, buttonY, buttonW, buttonH);
                SetFocus(Ui.Inside(mouseX, mouseY, fieldX, fieldY, fieldW, fieldH));
                break;
            case NxEventType.MouseUp when e.Button == 1:
                if (buttonPressed && Ui.Inside(e.X, e.Y, buttonX, buttonY, buttonW, buttonH))
                {
                    clicks++;
                }

                buttonPressed = false;
                break;
            case NxEventType.KeyDown:
                OnKey(e.Key);
                break;
            case NxEventType.TextInput when focused:
                {
                    int n = NxUtil.EventText(ref e, Scratch);
                    int room = Input.Length - inputLen;
                    if (n > room)
                    {
                        n = room;
                    }

                    Scratch.AsSpan(0, n).CopyTo(Input.AsSpan(inputLen));
                    inputLen += n;
                    compositionLen = 0;
                    break;
                }

            case NxEventType.TextEditing when focused:
                compositionLen = NxUtil.EventText(ref e, Composition);
                break;
        }
    }

    private static void OnKey(int key)
    {
        if (key == NxKey.Escape || key == NxKey.AcBack)
        {
            if (focused)
            {
                SetFocus(false);
            }
            else
            {
                running = false;
            }

            return;
        }

        if (!focused)
        {
            return;
        }

        if (key == NxKey.Backspace && compositionLen == 0 && inputLen > 0)
        {
            inputLen--;
            if (inputLen > 0 && char.IsLowSurrogate(Input[inputLen]) && char.IsHighSurrogate(Input[inputLen - 1]))
            {
                inputLen--;
            }
        }
        else if (key == NxKey.Return)
        {
            SetFocus(false);
        }
    }

    private static void SetFocus(bool on)
    {
        if (on == focused)
        {
            return;
        }

        focused = on;
        compositionLen = 0;
        Nx.TextInput(on ? 1 : 0, fieldX, fieldY, fieldW, fieldH);
    }

    // ------------------------------------------------------------------ drawing

    private static void DrawUi()
    {
        float s = info.UiScale > 0 ? info.UiScale : 1;
        float screenW = info.Width, screenH = info.Height;
        float pad = 24 * s;
        float contentW = MathF.Min(screenW - 2 * pad, 640 * s);
        uint text = Ui.Rgba(232, 234, 240);
        uint dim = Ui.Rgba(140, 146, 160);
        uint accent = Ui.Rgba(59, 110, 245);

        // заголовок ужимается до ширины экрана, строка статистики — тоже
        ReadOnlySpan<char> title = "Nexus Studio — прототип";
        float titleSize = Ui.Fit(title, 30 * s, contentW);
        float y = pad + titleSize;
        Ui.Text(title, pad, y, titleSize, text);
        ReadOnlySpan<char> stats = StatsLine();
        float statsSize = Ui.Fit(stats, 16 * s, contentW);
        y += 10 * s + statsSize * 1.2f;
        Ui.Text(stats, pad, y, statsSize, dim);

        // кнопка; счётчик справа, а если не помещается — под ней
        buttonX = pad;
        buttonY = y + 28 * s;
        buttonW = MathF.Min(240 * s, contentW);
        buttonH = 56 * s;
        bool hover = Ui.Inside(mouseX, mouseY, buttonX, buttonY, buttonW, buttonH);
        uint bg = buttonPressed && hover ? Ui.Rgba(40, 82, 200) : hover ? Ui.Rgba(84, 132, 255) : accent;
        Ui.Rect(buttonX, buttonY, buttonW, buttonH, bg, 14 * s);
        ReadOnlySpan<char> label = "Нажми меня";
        float lw = Ui.Measure(label, 22 * s);
        Ui.Text(label, buttonX + (buttonW - lw) * 0.5f, Ui.CenterBaseline(buttonY, buttonH, 22 * s), 22 * s, Ui.Rgba(255, 255, 255));

        Span<char> count = Line;
        "Нажатий: ".AsSpan().CopyTo(count);
        int len = 9;
        clicks.TryFormat(count[len..], out int w, default, CultureInfo.InvariantCulture);
        len += w;
        float countSize = 20 * s;
        float countW = Ui.Measure(count[..len], countSize);
        y = buttonY + buttonH;
        if (buttonX + buttonW + 20 * s + countW <= pad + contentW)
        {
            Ui.Text(count[..len], buttonX + buttonW + 20 * s, Ui.CenterBaseline(buttonY, buttonH, countSize), countSize, text);
        }
        else
        {
            y += 12 * s + countSize;
            Ui.Text(count[..len], pad, y, countSize, text);
        }

        // поле ввода во всю доступную ширину
        fieldX = pad;
        fieldY = y + 28 * s;
        fieldW = MathF.Min(460 * s, contentW);
        fieldH = 52 * s;
        bool fieldHover = Ui.Inside(mouseX, mouseY, fieldX, fieldY, fieldW, fieldH);
        Ui.Rect(fieldX, fieldY, fieldW, fieldH, focused ? accent : fieldHover ? Ui.Rgba(90, 96, 112) : Ui.Rgba(58, 63, 75), 10 * s);
        Ui.Rect(fieldX + 2 * s, fieldY + 2 * s, fieldW - 4 * s, fieldH - 4 * s, Ui.Rgba(30, 33, 40), 8 * s);
        float size = 20 * s;
        float baseline = Ui.CenterBaseline(fieldY, fieldH, size);
        float x = fieldX + 14 * s;
        if (inputLen == 0 && compositionLen == 0 && !focused)
        {
            Ui.Text("Введите текст…", x, baseline, size, dim);
        }
        else
        {
            x = Ui.Text(Input.AsSpan(0, inputLen), x, baseline, size, text);
            if (compositionLen > 0)
            {
                float start = x;
                x = Ui.Text(Composition.AsSpan(0, compositionLen), x, baseline, size, Ui.Rgba(255, 214, 102));
                Ui.Rect(start, baseline + 4 * s, x - start, 2 * s, Ui.Rgba(255, 214, 102));
            }

            if (focused && ((long)(SceneTime * 2) & 1) == 0)
            {
                Ui.Rect(x + 1 * s, fieldY + 12 * s, 2 * s, fieldH - 24 * s, text);
            }
        }

        float hint = 16 * s;
        y = Ui.TextWrapped("Кириллица, латиница и IME: ввод через системную клавиатуру.", pad, fieldY + fieldH + 32 * s, contentW, hint, hint * 1.4f, dim);

        // куб: справа от интерфейса на широком экране, под ним — на узком;
        // пока открыта экранная клавиатура, нижняя часть экрана занята (на телефоне примерно 45 %)
        float contentBottom = y + 24 * s;
        bool portrait = screenH > screenW;
        float bottom = portrait && focused ? screenH * 0.55f : screenH - pad;
        if (!portrait && pad + contentW + 200 * s < screenW)
        {
            cubeX = pad + contentW;
            cubeY = 0;
            cubeW = screenW - cubeX;
            cubeH = screenH;
        }
        else
        {
            cubeX = 0;
            cubeY = contentBottom;
            cubeW = screenW;
            cubeH = MathF.Max(bottom - contentBottom, 1);
        }
    }

    private static int BuildMeshes()
    {
        if (cube == 0 || cubeH < 40 || cubeW < 40)
        {
            return 0;
        }

        // проекция под прямоугольник (cubeX, cubeY, cubeW, cubeH): куб всегда целиком в нём
        float w = MathF.Max(info.Width, 1), h = MathF.Max(info.Height, 1);
        float aspect = cubeW / cubeH;
        float angle = (float)SceneTime;
        Matrix4x4 model = Matrix4x4.CreateRotationY(angle * 0.9f) * Matrix4x4.CreateRotationX(angle * 0.5f);
        Matrix4x4 view = Matrix4x4.CreateLookAt(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
        float fov = aspect >= 1 ? 40f : 2f * MathF.Atan(MathF.Tan(20f * MathF.PI / 180f) / aspect) * 180f / MathF.PI;
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov * MathF.PI / 180f, aspect, 0.1f, 50f);
        float cx = (cubeX + cubeW * 0.5f) / w * 2f - 1f;
        float cy = 1f - (cubeY + cubeH * 0.5f) / h * 2f;
        var toRect = new Matrix4x4(
            cubeW / w, 0, 0, 0,
            0, cubeH / h, 0, 0,
            0, 0, 1, 0,
            cx, cy, 0, 1);
        ref NxMeshDraw d = ref Meshes[0];
        d.Mesh = cube;
        d.Model = model;
        d.Mvp = model * view * proj * toRect;
        d.Color = new Vector4(0.95f, 0.58f, 0.2f, 1);
        d.Light = new Vector4(Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.6f)), 0.22f);
        return 1;
    }

    private static ReadOnlySpan<char> StatsLine()
    {
        Span<char> b = Line.AsSpan(40);
        int n = 0;
        n += Put(b[n..], BackendName());
        n += Put(b[n..], " · ");
        n += Int(b[n..], info.Width);
        n += Put(b[n..], "×");
        n += Int(b[n..], info.Height);
        n += Put(b[n..], " · ");
        frameMsSmooth.TryFormat(b[n..], out int w, "F1", CultureInfo.InvariantCulture);
        n += w;
        n += Put(b[n..], " мс · ");
        n += Int(b[n..], (int)allocLastFrame);
        n += Put(b[n..], " Б/кадр");
        return b[..n];
    }

    private static string BackendName() => info.Backend switch
    {
        NxBackend.D3D11 => "D3D11",
        NxBackend.Gles3 => "GLES3",
        NxBackend.GlCore => "GL",
        _ => "?",
    };

    private static int Put(Span<char> dst, ReadOnlySpan<char> s)
    {
        int n = Math.Min(s.Length, dst.Length);
        s[..n].CopyTo(dst);
        return n;
    }

    private static int Int(Span<char> dst, int v)
    {
        v.TryFormat(dst, out int w, default, CultureInfo.InvariantCulture);
        return w;
    }

    // ------------------------------------------------------------------ timing

    private static void Tick()
    {
        double now = Nx.Time();
        frameMs = (float)((now - lastTime) * 1000.0);
        lastTime = now;
        frameMsSmooth = frame == 0 ? frameMs : frameMsSmooth * 0.95f + frameMs * 0.05f;

        long alloc = GC.GetAllocatedBytesForCurrentThread();
        allocLastFrame = frame == 0 ? 0 : alloc - allocBase;
        allocBase = alloc;
        if (frame >= Warmup)
        {
            allocSinceWarmup += allocLastFrame;
        }

        if (maxFrames > 0 && frame < frameTimes.Length)
        {
            frameTimes[frame] = frameMs;
        }

        frame++;
    }

    private static void Report(double initMs, double firstFrameMs)
    {
        int n = (int)Math.Min(frame, frameTimes.Length);
        float[] t = frameTimes.AsSpan(Math.Min(Warmup, n), n - Math.Min(Warmup, n)).ToArray();
        Array.Sort(t);
        float avg = 0;
        foreach (float v in t)
        {
            avg += v;
        }

        avg = t.Length > 0 ? avg / t.Length : 0;
        float p99 = t.Length > 0 ? t[Math.Min(t.Length - 1, (int)(t.Length * 0.99f))] : 0;
        double sinceProcessStart = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        string report =
            $"nx.backend={BackendName()}\n" +
            $"nx.size={info.Width}x{info.Height}\n" +
            $"nx.init_ms={initMs:F1}\n" +
            $"nx.first_frame_ms={firstFrameMs:F1}\n" +
            $"nx.process_uptime_ms={sinceProcessStart:F0}\n" +
            $"nx.frames={frame}\n" +
            $"nx.frame_ms_avg={avg:F2}\n" +
            $"nx.frame_ms_p99={p99:F2}\n" +
            $"nx.alloc_bytes_after_warmup={allocSinceWarmup}\n" +
            $"nx.quads_last_frame={Ui.Count}";
        Console.WriteLine(report);
        NxUtil.Log(report);
    }

    private static int EnvInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
