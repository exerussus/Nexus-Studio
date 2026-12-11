using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

/// <summary>Installs the .NET SDK from the official release metadata, checked with its sha512.</summary>
internal static class DotnetSetup
{
    private const string Index = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json";

    public static async Task Install(string channel)
    {
        Out.Line($"  asking Microsoft for the latest .NET {channel} SDK");
        JsonArray index = JsonNode.Parse(await Net.GetString(Index).ConfigureAwait(false))?["releases-index"] as JsonArray
            ?? throw new SetupException(ExitCodes.Failed, "The .NET release index looks unexpected.");
        JsonNode entry = index.FirstOrDefault(e => Str(e?["channel-version"]) == channel)
            ?? throw new SetupException(ExitCodes.Failed, $".NET {channel} is not in the release index.");
        string sdk = Str(entry["latest-sdk"]) ?? throw new SetupException(ExitCodes.Failed, "No latest SDK in the release index.");
        string releasesUrl = Str(entry["releases.json"]) ?? throw new SetupException(ExitCodes.Failed, "No releases.json in the release index.");

        JsonArray releases = JsonNode.Parse(await Net.GetString(releasesUrl).ConfigureAwait(false))?["releases"] as JsonArray
            ?? throw new SetupException(ExitCodes.Failed, $"The .NET {channel} release list looks unexpected.");
        JsonArray? files = releases
            .SelectMany(r => (r?["sdks"] as JsonArray)?.AsEnumerable() ?? new[] { r?["sdk"] })
            .FirstOrDefault(s => Str(s?["version"]) == sdk)?["files"] as JsonArray;

        string rid = (Layout.IsWindows ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" + Layout.Arch;
        JsonNode file = files?
            .Where(f => Str(f?["rid"]) == rid && Str(f?["name"]) is { } n && (n.EndsWith(".zip", StringComparison.Ordinal) || n.EndsWith(".tar.gz", StringComparison.Ordinal)))
            .OrderBy(f => Str(f?["name"])!.EndsWith(".zip", StringComparison.Ordinal) ? 0 : 1)
            .FirstOrDefault()
            ?? throw new SetupException(ExitCodes.Failed, $"No .NET SDK {sdk} archive for {rid}.");
        string url = Str(file["url"]) ?? throw new SetupException(ExitCodes.Failed, "No download URL for the .NET SDK.");
        string hash = Str(file["hash"]) ?? throw new SetupException(ExitCodes.Failed, "No checksum for the .NET SDK, refusing to download.");

        string archive = await Net.Download(url, System.IO.Path.GetFileName(new Uri(url).AbsolutePath), 0, hash, "sha512").ConfigureAwait(false);
        Net.Extract(archive, Layout.DotnetRoot);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
}
