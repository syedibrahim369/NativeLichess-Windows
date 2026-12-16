using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web;

namespace NativeLichess.Lichess.OAuth;

/// <summary>
/// Listens once on http://127.0.0.1:{random port}/callback for the browser's OAuth redirect.
/// It is a bare TCP listener bound to the loopback address only, so it needs no admin rights
/// or URL reservation and nothing outside this computer can reach it.
/// </summary>
public sealed class LoopbackRedirectListener : IDisposable
{
    private const string CallbackPath = "/callback";
    private readonly TcpListener _listener;

    public LoopbackRedirectListener()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        RedirectUri = $"http://127.0.0.1:{port}{CallbackPath}";
    }

    public string RedirectUri { get; }

    /// <summary>Waits for the redirect and returns its query parameters (code, state, or error).</summary>
    public async Task<NameValueCollection> WaitForCallbackAsync(CancellationToken ct)
    {
        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            await using var stream = client.GetStream();
            string? target = await ReadRequestTargetAsync(stream, ct).ConfigureAwait(false);
            if (target is null) continue;

            int q = target.IndexOf('?');
            string path = q < 0 ? target : target[..q];
            if (path != CallbackPath)
            {
                // Browsers also ask for /favicon.ico and the like.
                await RespondAsync(stream, "404 Not Found", "", ct).ConfigureAwait(false);
                continue;
            }

            var query = HttpUtility.ParseQueryString(q < 0 ? "" : target[(q + 1)..]);
            bool failed = query["error"] is not null;
            string page = Page(
                failed ? "Sign-in was not completed" : "Signed in to NativeLichess",
                failed ? HttpUtility.HtmlEncode(query["error_description"] ?? query["error"]) ?? "" : "You can close this tab and go back to the app.");
            await RespondAsync(stream, "200 OK", page, ct).ConfigureAwait(false);
            return query;
        }
    }

    /// <summary>Reads the request line ("GET /callback?code=... HTTP/1.1") and the headers after it.</summary>
    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        int total = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            while (total < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                total += read;
                if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n")) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }

        string head = Encoding.ASCII.GetString(buffer, 0, total);
        int end = head.IndexOf("\r\n", StringComparison.Ordinal);
        string[] parts = (end < 0 ? head : head[..end]).Split(' ');
        return parts.Length >= 2 && parts[0] == "GET" ? parts[1] : null;
    }

    private static async Task RespondAsync(NetworkStream stream, string status, string html, CancellationToken ct)
    {
        byte[] body = Encoding.UTF8.GetBytes(html);
        string head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    private static string Page(string title, string message) => $$"""
        <!doctype html>
        <html><head><meta charset="utf-8"><title>{{title}}</title>
        <style>
          body { font-family: "Segoe UI", system-ui, sans-serif; background: #262421; color: #bababa;
                 display: grid; place-items: center; height: 100vh; margin: 0; }
          div { text-align: center; } h1 { color: #fff; font-weight: 600; font-size: 22px; }
        </style></head>
        <body><div><h1>{{title}}</h1><p>{{message}}</p></div></body></html>
        """;

    public void Dispose() => _listener.Stop();
}
