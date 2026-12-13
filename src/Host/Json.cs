using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace NexusStudio.Host;

/// <summary>Writing JSON without reflection (NativeAOT): a writer over a buffer, as text.</summary>
internal static class Json
{
    public static string Write(Action<Utf8JsonWriter> body, bool indented = false)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            body(w);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double Num(JsonElement e, string name, double fallback) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public static bool Bool(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    public static string[] Args(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out JsonElement a) || a.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new string[a.GetArrayLength()];
        int i = 0;
        foreach (JsonElement x in a.EnumerateArray())
        {
            list[i++] = x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.GetRawText();
        }

        return list;
    }

    /// <summary>Writes a file whole: a temporary next to it, then a rename over it (retried: Windows refuses while it is open).</summary>
    public static void WriteAtomic(string path, string text)
    {
        string tmp = path + ".tmp-" + Environment.ProcessId + "-" + Environment.CurrentManagedThreadId;
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        for (int i = 0; ; i++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && i < 10)
            {
                System.Threading.Thread.Sleep(30);
            }
        }
    }
}
