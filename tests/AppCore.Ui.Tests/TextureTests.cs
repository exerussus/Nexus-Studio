using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NexusStudio.UiTool;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>
/// The texture import step (tools/UiTool Textures): rules, format choice, sizes, the container; with the native half
/// built (native/texenc), every format is encoded and decoded back and compared with the source.
/// </summary>
internal static unsafe class TextureTests
{
    public static void Register()
    {
        Program.Add("textures: path masks", () =>
        {
            Assert.True(Textures.Glob("Assets/**").IsMatch("Assets/a/b/c.png"), "** — any depth");
            Assert.True(Textures.Glob("Assets/**/x.png").IsMatch("Assets/x.png"), "**/ — also none");
            Assert.True(Textures.Glob("Assets/**/x.png").IsMatch("Assets/a/b/x.png"), "**/ — several");
            Assert.True(Textures.Glob("Assets/*.png").IsMatch("Assets/a.png"), "* in a name");
            Assert.True(!Textures.Glob("Assets/*.png").IsMatch("Assets/a/b.png"), "* stays in its folder");
            Assert.True(Textures.Glob("Assets/icon?.png").IsMatch("Assets/icon1.png"), "?");
            Assert.True(!Textures.Glob("Assets/a.png").IsMatch("Assets/aXpng"), "a dot is a dot");
        });

        Program.Add("textures: rules — later over earlier, a platform over its rule, unknown settings reported", () =>
        {
            var problems = new List<string>();
            Textures.RuleSet set = Textures.ParseRules("""
                {
                  // comments are allowed
                  "default": { "maxSize": 2048, "compression": "normal" },
                  "rules": [
                    { "path": "Assets/Art/**", "maxSize": 1024, "mipmaps": true, "android": { "compression": "high" } },
                    { "path": "Assets/Art/icons/*.png", "compression": "none" },
                  ]
                }
                """, "textures.json", problems);
            Assert.True(problems.Count == 0, "parsed: " + string.Join("; ", problems));
            Textures.Settings a = set.For("Assets/Art/hero.png", "windows");
            Assert.True(a.MaxSize == 1024 && a.Mipmaps && a.Compression == "normal", "the rule on Windows");
            Textures.Settings b = set.For("Assets/Art/hero.png", "android");
            Assert.True(b.Compression == "high", "its Android override");
            Textures.Settings c = set.For("Assets/Art/icons/a.png", "android");
            Assert.True(c.Compression == "none" && c.MaxSize == 1024, "a later rule over the earlier one's override");
            Textures.Settings d = set.For("Assets/Other/x.png", "windows");
            Assert.True(d.MaxSize == 2048 && !d.Mipmaps, "the default");
            Textures.ParseRules("{ \"default\": { \"maxsize\": 5 } }", "t.json", problems);
            Textures.ParseRules("{ \"rules\": [ { \"path\": \"**\", \"android\": { \"compression\": \"extreme\" } } ] }", "t.json", problems);
            Assert.True(problems.Count == 2, "an unknown setting and a bad value: " + string.Join("; ", problems));
        });

        Program.Add("textures: formats by platform and compression (Unity's choices)", () =>
        {
            var s = new Textures.Settings();
            Assert.True(Textures.FormatOf(s, "windows", false) == 2 && Textures.FormatOf(s, "windows", true) == 4, "normal: BC1 opaque, BC7 alpha");
            s.Compression = "low";
            Assert.True(Textures.FormatOf(s, "windows", false) == 2 && Textures.FormatOf(s, "windows", true) == 3, "low: BC1 / BC3");
            s.Compression = "high";
            Assert.True(Textures.FormatOf(s, "windows", false) == 4, "high: BC7");
            s.Compression = "normal";
            Assert.True(Textures.FormatOf(s, "android", true) == 18, "Android normal: ASTC 6x6");
            s.Compression = "low";
            Assert.True(Textures.FormatOf(s, "ios", false) == 19, "low: ASTC 8x8");
            s.Compression = "high";
            Assert.True(Textures.FormatOf(s, "android", false) == 16, "high: ASTC 4x4");
            s.Compression = "none";
            Assert.True(Textures.FormatOf(s, "android", true) == 1, "none: RGBA32");
            s.Format = "astc5x5";
            Assert.True(Textures.FormatOf(s, "windows", true) == 17, "an explicit format wins");
        });

        Program.Add("textures: Max Size keeps the aspect; block formats get whole 4x4 blocks", () =>
        {
            Assert.True(Textures.TargetSize(4000, 2000, 1024, 18) == (1024, 512), "scaled down");
            Assert.True(Textures.TargetSize(300, 200, 1024, 18) == (300, 200), "never up");
            Assert.True(Textures.TargetSize(1254, 1254, 2048, 2) == (1256, 1256), "BC: the nearest multiple of 4");
            Assert.True(Textures.TargetSize(2, 3, 2048, 4) == (4, 4), "BC: at least one block");
            Assert.True(Textures.TargetSize(1254, 1254, 2048, 1) == (1254, 1254), "RGBA as is");
        });

        Program.Add("textures: the container header and levels", () =>
        {
            byte[] c = Textures.Container(18, 4 | 2, 13, 7, new List<byte[]> { new byte[96], new byte[32] });
            Assert.True(c[0] == 'N' && c[1] == 'X' && c[2] == 'T' && c[3] == 'X' && c[4] == 1, "magic and version");
            Assert.True(c[5] == 18 && c[6] == 6 && c[7] == 2, "format, flags, levels");
            Assert.True(BitConverter.ToUInt32(c, 8) == 13 && BitConverter.ToUInt32(c, 12) == 7, "size");
            Assert.True(BitConverter.ToUInt32(c, 16) == 96 && BitConverter.ToUInt32(c, 20) == 32 && c.Length == 24 + 128, "level sizes and data");
        });

        Program.Add("textures: every format encodes and decodes back close to the source", () =>
        {
            string? lib = NativeLib();
            if (lib == null || !TexEnc.Load(lib))
            {
                Console.WriteLine("    (skipped: native/texenc is not built on this machine)");
                return;
            }

            const int w = 61, h = 45; // not a multiple of any block: edge blocks are partial
            byte[] src = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    src[i] = (byte)(x * 255 / (w - 1));
                    src[i + 1] = (byte)(y * 255 / (h - 1));
                    src[i + 2] = (byte)((x + y) * 2);
                    src[i + 3] = (byte)(255 - x * 2);
                }
            }

            int[] formats = { 2, 3, 4, 16, 17, 18, 19 };
            double[] minPsnr = { 35, 36, 38, 44, 42, 40, 37 };
            var measured = new System.Text.StringBuilder();
            fixed (byte* p = src)
            {
                for (int k = 0; k < formats.Length; k++)
                {
                    int f = formats[k];
                    bool alpha = f != 2;
                    var blob = new byte[(int)TexEnc.LevelSize(f, w, h)];
                    var back = new byte[w * h * 4];
                    fixed (byte* o = blob)
                    fixed (byte* d = back)
                    {
                        int bw, bh;
                        TexEnc.Block(f, &bw, &bh);
                        Assert.True(TexEnc.EncodeRows(f, p, w, h, 1, alpha ? 1 : 0, 1, 0, (h + bh - 1) / bh, o) == 1, Textures.FormatName(f) + " encodes");
                        Assert.True(TexEnc.Decode(f, o, w, h, 1, d) == 1, Textures.FormatName(f) + " decodes");
                    }

                    double se = 0;
                    int channels = alpha ? 4 : 3;
                    for (int i = 0; i < w * h; i++)
                    {
                        for (int ch = 0; ch < channels; ch++)
                        {
                            double diff = back[i * 4 + ch] - src[i * 4 + ch];
                            se += diff * diff;
                        }
                    }

                    double psnr = 10 * Math.Log10(255.0 * 255 / Math.Max(1e-9, se / (w * h * channels)));
                    measured.Append(Textures.FormatName(f)).Append(' ').Append(psnr.ToString("0.0")).Append(" dB; ");
                    Assert.True(psnr >= minPsnr[k], Textures.FormatName(f) + ": " + psnr.ToString("0.0") + " dB (at least " + minPsnr[k] + ")");
                }
            }

            Console.WriteLine("    " + measured);
        });
    }

    /// <summary> The texture import library of this machine, when built (build/texenc/&lt;host&gt;). </summary>
    private static string? NativeLib()
    {
        string root = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && root.Length > 0; i++)
        {
            string win = Path.Combine(root, "build", "texenc", "win-x64", "Release", "nx_texenc.dll");
            string linux = Path.Combine(root, "build", "texenc", "linux-x64", "nx_texenc.so");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && File.Exists(win))
            {
                return win;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && File.Exists(linux))
            {
                return linux;
            }

            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
        }

        return null;
    }
}
