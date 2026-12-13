using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// HTTP API v1 on 127.0.0.1 (one request per connection, JSON). Every request carries the host's token
/// (<c>Authorization: Bearer …</c>), which only a reader of <c>.nexus/host.json</c> knows.
/// <list type="bullet">
/// <item><c>GET /v1/commands</c> — the catalog (as <c>help</c> sees it).</item>
/// <item><c>POST /v1/call</c> <c>{ command, args, wait, timeout, from }</c> — runs a command; waits up to
/// <c>wait</c> seconds for the result, otherwise answers with its id (state running).</item>
/// <item><c>POST /v1/batch</c> <c>{ batch: [...], onError, wait, timeout }</c> — a batch of steps, the efc format.</item>
/// <item><c>GET /v1/calls/{id}?wait=N</c>, <c>POST /v1/calls/{id}/cancel</c>.</item>
/// </list>
/// A call's answer: <c>{ id, state, phase, progress, asks, result: { ok, exitCode, error, reason, output, data, artifacts } }</c>.
/// </summary>
internal sealed class HttpApi
{
    private readonly HostState host;
    private TcpListener? listener;

    public HttpApi(HostState host) => this.host = host;

    public int Port { get; private set; }

    public void Start()
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(Accept) { IsBackground = true, Name = "nexus-http" }.Start();
    }

    public void Stop() => listener?.Stop();

    private void Accept()
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = listener!.AcceptTcpClient();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(static s => ((HttpApi)((object[])s!)[0]).Serve((TcpClient)((object[])s!)[1]), new object[] { this, client });
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 30000;
                NetworkStream s = client.GetStream();
                (string method, string target, Dictionary<string, string> headers, byte[] body) = Read(s);
                (int status, string json) = Handle(method, target, headers, body);
                byte[] payload = Encoding.UTF8.GetBytes(json);
                string head = "HTTP/1.1 " + status + " " + (status == 200 ? "OK" : status == 202 ? "Accepted" : "Error") + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " +
                    payload.Length + "\r\nConnection: close\r\n\r\n";
                s.Write(Encoding.ASCII.GetBytes(head));
                s.Write(payload);
            }
            catch (Exception e) when (e is IOException or FormatException or SocketException)
            {
            }
        }
    }

    private static (string, string, Dictionary<string, string>, byte[]) Read(Stream s)
    {
        var headerBytes = new MemoryStream();
        uint last4 = 0;
        while (last4 != 0x0D0A0D0A)
        {
            int b = s.ReadByte();
            if (b < 0)
            {
                throw new IOException("closed");
            }

            headerBytes.WriteByte((byte)b);
            last4 = (last4 << 8) | (uint)b;
            if (headerBytes.Length > 65536)
            {
                throw new FormatException("headers too long");
            }
        }

        string[] lines = Encoding.ASCII.GetString(headerBytes.ToArray()).Split("\r\n");
        string[] first = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
            }
        }

        int length = headers.TryGetValue("Content-Length", out string? cl) ? int.Parse(cl, CultureInfo.InvariantCulture) : 0;
        if (length > 4 << 20)
        {
            throw new FormatException("body too large");
        }

        byte[] body = new byte[length];
        int read = 0;
        while (read < length)
        {
            int n = s.Read(body, read, length - read);
            if (n <= 0)
            {
                throw new IOException("closed");
            }

            read += n;
        }

        return (first[0], first.Length > 1 ? first[1] : "/", headers, body);
    }

    private (int, string) Handle(string method, string target, Dictionary<string, string> headers, byte[] body)
    {
        if (!headers.TryGetValue("Authorization", out string? auth) || auth != "Bearer " + host.Token)
        {
            return (401, Error(Exit.Denied, "bad-token", "a token is needed (.nexus/host.json)"));
        }

        string path = target;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        int q = target.IndexOf('?');
        if (q >= 0)
        {
            path = target.Substring(0, q);
            foreach (string pair in target.Substring(q + 1).Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                query[eq < 0 ? pair : pair.Substring(0, eq)] = eq < 0 ? "" : Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
        }

        try
        {
            if (method == "GET" && path == "/v1/commands")
            {
                return (200, Json.Write(w =>
                {
                    w.WriteStartObject();
                    w.WriteString("version", HostState.Version);
                    w.WriteNumber("registry", host.Registry.Version);
                    w.WritePropertyName("commands");
                    host.Registry.WriteCatalog(w);
                    w.WriteEndObject();
                }));
            }

            if (method == "POST" && (path == "/v1/call" || path == "/v1/batch"))
            {
                using JsonDocument doc = JsonDocument.Parse(body.Length == 0 ? "{}"u8.ToArray() : body);
                JsonElement r = doc.RootElement;
                double wait = Json.Num(r, "wait", 600);
                double timeout = Json.Num(r, "timeout", 0);
                string from = Json.Str(r, "from") ?? "http";
                Call call = path == "/v1/batch"
                    ? host.Calls.Start(null, "batch", Array.Empty<string>(), from, timeout, batch: r.GetRawText())
                    : host.Calls.Start(null, Json.Str(r, "command") ?? "", Json.Args(r, "args"), from, timeout);
                call.Done.Wait(TimeSpan.FromSeconds(Math.Clamp(wait, 0, 3600)));
                return (call.IsDone ? 200 : 202, Answer(call));
            }

            if (path.StartsWith("/v1/calls/", StringComparison.Ordinal))
            {
                string rest = path.Substring("/v1/calls/".Length);
                bool cancel = rest.EndsWith("/cancel", StringComparison.Ordinal);
                string id = cancel ? rest.Substring(0, rest.Length - "/cancel".Length) : rest;
                Call? call = host.Calls.Get(id);
                if (call == null)
                {
                    return (404, Error(Exit.BadArgs, Reasons.NotFound, "no call " + id + " (finished calls are kept " + Calls.KeepMinutes + " min)"));
                }

                if (cancel)
                {
                    call.Cancel.Cancel();
                    call.Done.Wait(TimeSpan.FromSeconds(10));
                }
                else if (query.TryGetValue("wait", out string? w) && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
                {
                    call.Done.Wait(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 3600)));
                }

                return (call.IsDone ? 200 : 202, Answer(call));
            }
        }
        catch (JsonException e)
        {
            return (400, Error(Exit.BadArgs, Reasons.BadRequest, "bad JSON: " + e.Message));
        }

        return (404, Error(Exit.NoCommand, Reasons.UnknownCommand, method + " " + path + ": no such endpoint"));
    }

    private static string Error(int code, string reason, string text) => Json.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("state", "done");
        w.WriteStartObject("result");
        CommandResult.Fail(code, reason, text).WriteFields(w, false);
        w.WriteEndObject();
        w.WriteEndObject();
    });

    public static string Answer(Call call) => Json.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("id", call.Id);
        w.WriteString("command", call.Command);
        w.WriteString("state", call.State);
        if (call.Phase.Length > 0)
        {
            w.WriteString("phase", call.Phase);
        }

        if (call.Progress is { } p)
        {
            w.WriteNumber("progress", p);
        }

        if (call.Asks != null)
        {
            w.WriteString("asks", call.Asks);
        }

        if (call.Result is { } r && call.IsDone)
        {
            w.WriteStartObject("result");
            r.WriteFields(w, false);
            w.WriteEndObject();
        }

        w.WriteEndObject();
    });
}
