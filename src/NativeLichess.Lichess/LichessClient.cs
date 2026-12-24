using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace NativeLichess.Lichess;

/// <summary>
/// Thin client over the Lichess HTTP API (https://lichess.org/api).
/// Every request asks for HTTP/3 (QUIC) first: some networks reset ordinary TCP+TLS connections to
/// lichess.org, and QUIC gets through. If QUIC itself is unavailable it falls back to HTTP/2.
/// </summary>
public sealed partial class LichessClient : IDisposable
{
    public static readonly Uri BaseUri = new("https://lichess.org");
    public static readonly Uri ExplorerUri = new("https://explorer.lichess.ovh");
    public const string UserAgent = "NativeLichess/0.1 (Windows; WinUI 3)";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    private readonly HttpMessageHandler _handler;
    private readonly HttpClient _http;
    private readonly HttpClient _streaming;

    public LichessClient(HttpMessageHandler? handler = null)
    {
        _handler = handler ?? CreateHandler();
        _http = new HttpClient(_handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
        _streaming = new HttpClient(_handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>The OAuth or personal API token, or null when signed out.</summary>
    public string? Token { get; set; }

    /// <summary>The HTTP version of the most recent response (3.0 when QUIC is in use).</summary>
    public Version? LastHttpVersion { get; private set; }

    public static SocketsHttpHandler CreateHandler() => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        ConnectCallback = DualStackConnector.ConnectAsync,
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
        EnableMultipleHttp2Connections = true,
    };

    /// <summary>Whether this machine can do QUIC (needs Windows 11 or a recent Windows 10 with TLS 1.3).</summary>
    public static bool IsHttp3Supported =>
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        && System.Net.Quic.QuicConnection.IsSupported;

    // ------------------------------------------------------------------ building requests

    public HttpRequestMessage MakeRequest(
        string path,
        HttpMethod? method = null,
        IEnumerable<KeyValuePair<string, string>>? query = null,
        IEnumerable<KeyValuePair<string, string>>? form = null,
        string? json = null,
        string accept = "application/json",
        bool authorized = true,
        Uri? baseUri = null)
    {
        var builder = new UriBuilder(new Uri(baseUri ?? BaseUri, path));
        if (query is not null) builder.Query = FormEncode(query);

        var request = new HttpRequestMessage(method ?? HttpMethod.Get, builder.Uri)
        {
            Version = HttpVersion.Version30,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd(accept);
        if (authorized && Token is { Length: > 0 } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (form is not null)
            request.Content = new StringContent(FormEncode(form), Encoding.UTF8, "application/x-www-form-urlencoded");
        else if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    public static string FormEncode(IEnumerable<KeyValuePair<string, string>> pairs) =>
        string.Join("&", pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    // ------------------------------------------------------------------ sending

    /// <summary>Sends a request and returns the body, throwing <see cref="LichessException"/> on any error.</summary>
    public async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken ct = default)
    {
        using (request)
        {
            using var response = await SendRawAsync(_http, request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            byte[] body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            ThrowIfError(response, body);
            return body;
        }
    }

    public async Task<string> SendForStringAsync(HttpRequestMessage request, CancellationToken ct = default) =>
        Encoding.UTF8.GetString(await SendAsync(request, ct).ConfigureAwait(false));

    public async Task<T> GetAsync<T>(string path, IEnumerable<KeyValuePair<string, string>>? query = null, CancellationToken ct = default) =>
        Decode<T>(await SendAsync(MakeRequest(path, query: query), ct).ConfigureAwait(false));

    public Task<byte[]> PostAsync(string path, IEnumerable<KeyValuePair<string, string>>? form = null, CancellationToken ct = default) =>
        SendAsync(MakeRequest(path, HttpMethod.Post, form: form ?? []), ct);

    /// <summary>Fetches a whole NDJSON response and decodes every line that parses as <typeparamref name="T"/>.</summary>
    public async Task<List<T>> NdJsonAsync<T>(string path, IEnumerable<KeyValuePair<string, string>>? query = null, CancellationToken ct = default)
    {
        string text = await SendForStringAsync(MakeRequest(path, query: query, accept: "application/x-ndjson"), ct).ConfigureAwait(false);
        return ParseNdJson<T>(text);
    }

    /// <summary>Decodes every line of an NDJSON body that parses as <typeparamref name="T"/>.</summary>
    public static List<T> ParseNdJson<T>(string text)
    {
        var result = new List<T>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (JsonSerializer.Deserialize<T>(line, Json) is T item) result.Add(item);
            }
            catch (JsonException)
            {
            }
        }
        return result;
    }

    /// <summary>Streams the non-empty lines of a long-lived NDJSON response (game streams, TV, events).</summary>
    public async IAsyncEnumerable<string> StreamLinesAsync(HttpRequestMessage request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using (request)
        {
            using var response = await SendRawAsync(_streaming, request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                byte[] body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                ThrowIfError(response, body);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException)
                {
                    throw new LichessException(null, "The connection was interrupted.", ex);
                }
                if (line is null) yield break;
                line = line.Trim();
                if (line.Length > 0) yield return line;
            }
        }
    }

    public IAsyncEnumerable<string> StreamAsync(string path, HttpMethod? method = null, IEnumerable<KeyValuePair<string, string>>? form = null, CancellationToken ct = default) =>
        StreamLinesAsync(MakeRequest(path, method, form: form, accept: "application/x-ndjson"), ct);

    // When QUIC fails to connect, use HTTP/2 for a while before trying HTTP/3 again.
    private static readonly TimeSpan Http3RetryAfter = TimeSpan.FromMinutes(5);
    private long _http3FailedAt; // Environment.TickCount64 of the last QUIC failure; 0 = never

    // Checked once every so often, and shared by the requests that start together.
    private readonly Lock _ipv6Lock = new();
    private Task<bool>? _ipv6Check;
    private long _ipv6CheckedAt;

    private Task<bool> IPv6IsBrokenAsync(string host)
    {
        if (_handler is not SocketsHttpHandler) return Task.FromResult(false); // tests supply their own handler
        lock (_ipv6Lock)
        {
            if (_ipv6Check is null || Environment.TickCount64 - _ipv6CheckedAt > Http3RetryAfter.TotalMilliseconds)
            {
                _ipv6CheckedAt = Environment.TickCount64;
                _ipv6Check = DualStackConnector.IsIPv6BrokenAsync(host);
            }
            return _ipv6Check;
        }
    }

    private bool Http3RecentlyFailed
    {
        get
        {
            long failedAt = Interlocked.Read(ref _http3FailedAt);
            return failedAt != 0 && Environment.TickCount64 - failedAt < Http3RetryAfter.TotalMilliseconds;
        }
    }

    /// <summary>
    /// Sends over HTTP/3 only (QUIC straight away, without first asking over TCP: on networks that reset
    /// TCP connections to lichess.org, that first TCP request would fail). Only if the QUIC connection
    /// itself cannot be made is the request sent again over HTTP/2.
    /// </summary>
    private async Task<HttpResponseMessage> SendRawAsync(HttpClient client, HttpRequestMessage request, HttpCompletionOption completion, CancellationToken ct)
    {
        try
        {
            bool tryHttp3 = request.Version == HttpVersion.Version30 && IsHttp3Supported && !Http3RecentlyFailed;
            if (tryHttp3 && await IPv6IsBrokenAsync(request.RequestUri!.Host).WaitAsync(ct).ConfigureAwait(false))
            {
                Interlocked.Exchange(ref _http3FailedAt, Environment.TickCount64);
                tryHttp3 = false;
            }
            if (!tryHttp3) return await SendOnceAsync(client, AsHttp2(request), completion, ct).ConfigureAwait(false);

            try
            {
                return await SendOnceAsync(client, request, completion, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (IsConnectFailure(ex))
            {
                Interlocked.Exchange(ref _http3FailedAt, Environment.TickCount64);
                return await SendOnceAsync(client, AsHttp2(Clone(request)), completion, ct).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new LichessException(null, ex.InnerException?.Message ?? ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new LichessException(null, "The request timed out.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpClient client, HttpRequestMessage request, HttpCompletionOption completion, CancellationToken ct)
    {
        var response = await client.SendAsync(request, completion, ct).ConfigureAwait(false);
        LastHttpVersion = response.Version;
        return response;
    }

    /// <summary>Failures that happen before the request reaches Lichess, so sending it again is safe.</summary>
    private static bool IsConnectFailure(HttpRequestException ex) =>
        ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.VersionNegotiationError
            or HttpRequestError.SecureConnectionError;

    private static HttpRequestMessage AsHttp2(HttpRequestMessage request)
    {
        request.Version = HttpVersion.Version20;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        return request;
    }

    private static HttpRequestMessage Clone(HttpRequestMessage request)
    {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content };
        foreach (var header in request.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return copy;
    }

    private static void ThrowIfError(HttpResponseMessage response, byte[] body)
    {
        if (response.IsSuccessStatusCode) return;
        int status = (int)response.StatusCode;
        string message = response.ReasonPhrase ?? status.ToString();
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error))
                {
                    message = error.ValueKind == JsonValueKind.String
                        ? error.GetString()!
                        : string.Join(", ", error.EnumerateObject().Select(p => $"{p.Name}: {p.Value}"));
                }
                else if (root.TryGetProperty("error_description", out var description))
                {
                    message = description.GetString() ?? message;
                }
            }
        }
        catch (JsonException)
        {
        }
        throw new LichessException(status, message);
    }

    public static T Decode<T>(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, Json) ?? throw new JsonException("empty response");
        }
        catch (JsonException ex)
        {
            throw new LichessException(200, $"Unexpected response from Lichess ({ex.Message})", ex);
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _streaming.Dispose();
        _handler.Dispose();
    }
}
