using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GreenView;

internal sealed class FilterService : IDisposable
{
    public const int ProxyPort = 17890;
    public const int WarnPort = 17891;

    private readonly AppStore _store;
    private readonly Action<string> _onBlocked;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _proxy;
    private TcpListener? _warn;
    private Task? _proxyLoop;
    private Task? _warnLoop;

    public FilterService(AppStore store, Action<string> onBlocked)
    {
        _store = store;
        _onBlocked = onBlocked;
    }

    public bool Running => _proxy is not null;

    public void Start()
    {
        if (Running)
            return;

        _proxy = new TcpListener(IPAddress.Loopback, ProxyPort);
        _warn = new TcpListener(IPAddress.Loopback, WarnPort);
        _proxy.Start();
        _warn.Start();
        _proxyLoop = Task.Run(() => AcceptLoop(_proxy, HandleProxyClient, _cts.Token));
        _warnLoop = Task.Run(() => AcceptLoop(_warn, HandleWarnClient, _cts.Token));
    }

    public void Stop()
    {
        _cts.Cancel();
        try { _proxy?.Stop(); } catch { /* ignore */ }
        try { _warn?.Stop(); } catch { /* ignore */ }
        _proxy = null;
        _warn = null;
    }

    public void Dispose() => Stop();

    private static async Task AcceptLoop(TcpListener listener, Func<TcpClient, Task> handler, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = Task.Run(() => handler(client), token);
        }
    }

    private async Task HandleProxyClient(TcpClient client)
    {
        using (client)
        {
            using var stream = client.GetStream();
            try
            {
                var headerBytes = await ReadHeaders(stream);
                if (headerBytes.Length == 0)
                    return;

                var headerText = Encoding.ASCII.GetString(headerBytes);
                var firstLine = headerText.Split("\r\n", 2)[0];
                var parts = firstLine.Split(' ');
                if (parts.Length < 2)
                    return;

                var method = parts[0].ToUpperInvariant();
                var target = parts[1];

                if (method == "CONNECT")
                {
                    await HandleConnect(stream, target);
                    return;
                }

                await HandleHttp(stream, method, target, headerText, headerBytes);
            }
            catch
            {
                // shortcut: drop broken proxy sessions, add structured logging if users report silent failures
            }
        }
    }

    private async Task HandleConnect(NetworkStream client, string target)
    {
        var host = HostFromConnect(target);
        if (IsBlocked(host))
        {
            Block(host);
            var body = Encoding.UTF8.GetBytes("blocked");
            var resp = $"HTTP/1.1 403 Forbidden\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await client.WriteAsync(Encoding.ASCII.GetBytes(resp));
            await client.WriteAsync(body);
            return;
        }

        var (remoteHost, remotePort) = SplitHostPort(target, 443);
        using var remote = new TcpClient();
        await remote.ConnectAsync(remoteHost, remotePort);
        await client.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"));
        using var remoteStream = remote.GetStream();
        await PumpBoth(client, remoteStream);
    }

    private async Task HandleHttp(NetworkStream client, string method, string target, string headerText, byte[] headerBytes)
    {
        if (!TryGetHttpTarget(target, headerText, out var host, out var port, out var path))
        {
            await WriteSimple(client, 400, "bad request");
            return;
        }

        if (IsBlocked(host))
        {
            Block(host);
            var location = $"http://127.0.0.1:{WarnPort}/warn?host={Uri.EscapeDataString(host)}";
            var resp = $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
            await client.WriteAsync(Encoding.ASCII.GetBytes(resp));
            return;
        }

        using var remote = new TcpClient();
        await remote.ConnectAsync(host, port);
        using var remoteStream = remote.GetStream();

        var rebuilt = RebuildHttpRequest(method, path, headerText);
        await remoteStream.WriteAsync(rebuilt);

        // shortcut: only Content-Length bodies are forwarded; upgrade if chunked uploads must pass through the proxy
        var contentLength = GetContentLength(headerText);
        if (contentLength > 0)
            await CopyExact(client, remoteStream, contentLength);

        await PumpBoth(client, remoteStream);
    }

    private async Task HandleWarnClient(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            try
            {
                var headerBytes = await ReadHeaders(stream);
                var headerText = Encoding.ASCII.GetString(headerBytes);
                var firstLine = headerText.Split("\r\n")[0];
                var path = firstLine.Split(' ').ElementAtOrDefault(1) ?? "/";
                var host = "";
                var q = path.IndexOf("host=", StringComparison.OrdinalIgnoreCase);
                if (q >= 0)
                    host = Uri.UnescapeDataString(path[(q + 5)..].Split('&')[0]);

                var html = BuildWarnHtml(host);
                var body = Encoding.UTF8.GetBytes(html);
                var resp = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
                await stream.WriteAsync(body);
            }
            catch
            {
                // ignore warning-page disconnects
            }
        }
    }

    private bool IsBlocked(string host) =>
        _store.State.ProtectionEnabled &&
        DomainMatcher.ShouldBlock(host, _store.State.Blocklist, _store.State.Whitelist);

    private void Block(string host)
    {
        _store.AddLog(host, "拦截");
        _onBlocked(host);
    }

    private string BuildWarnHtml(string host)
    {
        var title = WebEncode(_store.State.WarnTitle);
        var message = WebEncode(_store.State.WarnMessage);
        var safeHost = WebEncode(DomainMatcher.NormalizeHost(host));
        return "<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><title>" + title +
               "</title><style>body{font-family:Segoe UI,Microsoft YaHei,sans-serif;background:#121212;color:#e6e6e6;display:flex;min-height:100vh;align-items:center;justify-content:center;margin:0}" +
               ".card{background:#1e1e1e;border:1px solid #3a3a3a;border-radius:12px;padding:32px 36px;max-width:520px;box-shadow:0 8px 24px rgba(0,0,0,.4)}" +
               "h1{margin:0 0 12px;color:#3ddc84}p{line-height:1.6}.host{font-weight:700}a{display:inline-block;margin-top:16px;background:#3ddc84;color:#121212;text-decoration:none;padding:8px 16px;border-radius:6px}</style></head><body><div class=\"card\"><h1>" +
               title + "</h1><p>" + message + "</p><p>当前网站：<span class=\"host\">" + safeHost +
               "</span></p><a href=\"about:blank\">离开</a></div></body></html>";
    }

    private static string WebEncode(string value) =>
        System.Net.WebUtility.HtmlEncode(value);

    private static async Task<byte[]> ReadHeaders(NetworkStream stream)
    {
        var buffer = new MemoryStream();
        var tmp = new byte[1];
        while (buffer.Length < 32 * 1024)
        {
            var n = await stream.ReadAsync(tmp);
            if (n == 0)
                break;
            buffer.WriteByte(tmp[0]);
            if (buffer.Length >= 4)
            {
                var data = buffer.GetBuffer();
                var len = (int)buffer.Length;
                if (data[len - 4] == '\r' && data[len - 3] == '\n' && data[len - 2] == '\r' && data[len - 1] == '\n')
                    break;
            }
        }
        return buffer.ToArray();
    }

    private static bool TryGetHttpTarget(string target, string headerText, out string host, out int port, out string path)
    {
        host = "";
        port = 80;
        path = "/";
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
        {
            host = uri.Host;
            port = uri.Port;
            path = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
            return host.Length > 0;
        }

        var hostHeader = GetHeader(headerText, "Host");
        if (string.IsNullOrWhiteSpace(hostHeader))
            return false;
        (host, port) = SplitHostPort(hostHeader, 80);
        path = target.StartsWith('/') ? target : "/";
        return host.Length > 0;
    }

    private static string HostFromConnect(string target) => SplitHostPort(target, 443).Host;

    private static (string Host, int Port) SplitHostPort(string value, int defaultPort)
    {
        value = value.Trim();
        if (value.StartsWith('['))
        {
            var end = value.IndexOf(']');
            var host = end > 0 ? value[1..end] : value;
            var port = defaultPort;
            if (end > 0 && end + 1 < value.Length && value[end + 1] == ':' && int.TryParse(value[(end + 2)..], out var parsed))
                port = parsed;
            return (host, port);
        }

        var colon = value.LastIndexOf(':');
        if (colon > 0 && int.TryParse(value[(colon + 1)..], out var p))
            return (value[..colon], p);
        return (value, defaultPort);
    }

    private static string? GetHeader(string headerText, string name)
    {
        foreach (var line in headerText.Split("\r\n"))
        {
            var idx = line.IndexOf(':');
            if (idx <= 0)
                continue;
            if (line[..idx].Equals(name, StringComparison.OrdinalIgnoreCase))
                return line[(idx + 1)..].Trim();
        }
        return null;
    }

    private static int GetContentLength(string headerText)
    {
        var value = GetHeader(headerText, "Content-Length");
        return int.TryParse(value, out var n) && n > 0 ? n : 0;
    }

    private static byte[] RebuildHttpRequest(string method, string path, string headerText)
    {
        var lines = headerText.Split("\r\n");
        var sb = new StringBuilder();
        sb.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0)
                break;
            if (line.StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase))
                continue;
            sb.Append(line).Append("\r\n");
        }
        sb.Append("\r\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static async Task CopyExact(NetworkStream from, NetworkStream to, int count)
    {
        var buffer = new byte[8192];
        var left = count;
        while (left > 0)
        {
            var n = await from.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, left)));
            if (n == 0)
                break;
            await to.WriteAsync(buffer.AsMemory(0, n));
            left -= n;
        }
    }

    private static async Task PumpBoth(NetworkStream a, NetworkStream b)
    {
        var t1 = Pump(a, b);
        var t2 = Pump(b, a);
        await Task.WhenAny(t1, t2);
        try { a.Close(); } catch { /* ignore */ }
        try { b.Close(); } catch { /* ignore */ }
        try { await Task.WhenAll(t1, t2); } catch { /* ignore */ }
    }

    private static async Task Pump(NetworkStream from, NetworkStream to)
    {
        var buffer = new byte[8192];
        try
        {
            while (true)
            {
                var n = await from.ReadAsync(buffer);
                if (n == 0)
                    break;
                await to.WriteAsync(buffer.AsMemory(0, n));
            }
        }
        catch
        {
            // connection closed
        }
    }

    private static async Task WriteSimple(NetworkStream stream, int code, string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var resp = $"HTTP/1.1 {code} ERR\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(resp));
        await stream.WriteAsync(body);
    }
}
