using System;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

/// <summary>Downloads with resume and checksum, unpacks through a temporary folder.</summary>
internal static class Net
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NexusStudio-Setup/1");
        return c;
    }

    public static async Task<string> GetString(string url)
    {
        try
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
            return await Http.GetStringAsync(new Uri(url), cts.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new SetupException(ExitCodes.Failed, $"Cannot reach {new Uri(url).Host}: {e.Message}\nCheck the internet connection (or proxy) and run setup again.");
        }
    }

    /// <summary>Downloads into the cache; an interrupted download continues where it stopped.</summary>
    public static async Task<string> Download(string url, string fileName, long size, string hash, string algorithm = "sha256")
    {
        Directory.CreateDirectory(Layout.Cache);
        string dest = Path.Combine(Layout.Cache, fileName);
        if (File.Exists(dest))
        {
            if (Matches(dest, hash, algorithm))
            {
                Out.Line($"  using cached {fileName}");
                return dest;
            }

            File.Delete(dest);
        }

        string part = dest + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
        if (have > 0)
        {
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        }

        HttpResponseMessage resp;
        try
        {
            resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new SetupException(ExitCodes.Failed, $"Download failed ({new Uri(url).Host}): {e.Message}\nRun setup again; it continues where it stopped.");
        }

        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                have = 0;
                File.Delete(part);
                throw new SetupException(ExitCodes.Failed, "The partial download did not match the server. Run setup again.");
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new SetupException(ExitCodes.Failed, $"Download failed: {(int)resp.StatusCode} {resp.ReasonPhrase} for {url}");
            }

            bool append = resp.StatusCode == HttpStatusCode.PartialContent;
            if (!append)
            {
                have = 0;
            }

            long total = size > 0 ? size : (resp.Content.Headers.ContentLength ?? 0) + have;
            Out.Line(have > 0 && append ? $"  resuming {fileName} at {Mb(have)}" : $"  downloading {fileName}");
            using Stream src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using (var dst = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                byte[] buf = new byte[1 << 20];
                long done = have;
                var clock = Stopwatch.StartNew();
                long lastShown = -1;
                int read;
                while ((read = await src.ReadAsync(buf).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read)).ConfigureAwait(false);
                    done += read;
                    // в живой консоли — раз в секунду; в логе (nexus-dev, CI) — раз в 10 %
                    long mark = Console.IsOutputRedirected
                        ? (total > 0 ? done * 10 / total : done / (50L << 20))
                        : clock.ElapsedMilliseconds / 1000;
                    if (mark != lastShown)
                    {
                        lastShown = mark;
                        Progress(done, total);
                    }
                }

                Progress(done, total);
                Console.WriteLine();
            }
        }

        if (!Matches(part, hash, algorithm))
        {
            File.Delete(part);
            throw new SetupException(ExitCodes.Failed, $"Checksum mismatch for {fileName}. The file was deleted; run setup again.");
        }

        File.Move(part, dest, true);
        return dest;
    }

    /// <summary>Unpacks into dest. A single top folder in the archive is flattened.</summary>
    public static void Extract(string archive, string dest)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(dest)) ?? throw new SetupException(ExitCodes.Failed, "Bad path " + dest);
        Directory.CreateDirectory(parent);
        string tmp = Path.Combine(parent, "." + Path.GetFileName(dest) + ".tmp");
        if (Directory.Exists(tmp))
        {
            Directory.Delete(tmp, true);
        }

        Directory.CreateDirectory(tmp);
        Out.Line($"  unpacking to {dest}");
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archive, tmp, true);
        }
        else if (archive.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || archive.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            using FileStream fs = File.OpenRead(archive);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gz, tmp, true);
        }
        else
        {
            throw new SetupException(ExitCodes.Failed, "Unknown archive type: " + archive);
        }

        string[] top = Directory.GetFileSystemEntries(tmp);
        string src = top.Length == 1 && Directory.Exists(top[0]) ? top[0] : tmp;
        if (Directory.Exists(dest))
        {
            Directory.Delete(dest, true);
        }

        Directory.Move(src, dest);
        if (src != tmp)
        {
            Directory.Delete(tmp, true);
        }
    }

    private static bool Matches(string file, string hash, string algorithm)
    {
        using FileStream fs = File.OpenRead(file);
        byte[] actual = algorithm == "sha512" ? SHA512.HashData(fs) : SHA256.HashData(fs);
        return string.Equals(Convert.ToHexStringLower(actual), hash.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static void Progress(long done, long total)
    {
        string text = total > 0 ? $"  {Mb(done)} / {Mb(total)}  {done * 100 / total,3}%" : $"  {Mb(done)}";
        if (Console.IsOutputRedirected)
        {
            Console.WriteLine(text);
        }
        else
        {
            Console.Write("\r" + text.PadRight(40));
        }
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
}
