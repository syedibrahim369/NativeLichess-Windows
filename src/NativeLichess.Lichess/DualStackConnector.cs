using System.Net;
using System.Net.Sockets;

namespace NativeLichess.Lichess;

/// <summary>
/// Connects over whichever of IPv6 and IPv4 works. Some networks hand out IPv6 addresses that never
/// answer; .NET tries addresses one after the other, so it times out on those before it gets to IPv4.
/// This starts the next address shortly after the last one and keeps the first that connects
/// ("Happy Eyeballs", RFC 8305), as browsers do.
/// </summary>
public static class DualStackConnector
{
    /// <summary>How long an address has to itself before the next one is tried alongside it.</summary>
    private static readonly TimeSpan Stagger = TimeSpan.FromMilliseconds(250);

    /// <summary>For <see cref="SocketsHttpHandler.ConnectCallback"/>.</summary>
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct).ConfigureAwait(false);
        var socket = await RaceAsync(Interleave(addresses).Select(a => new IPEndPoint(a, context.DnsEndPoint.Port)).ToList(), ct).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    /// <summary>
    /// True when <paramref name="host"/> has IPv6 addresses that don't answer while its IPv4 ones do.
    /// QUIC would then wait 10 seconds on IPv6 before giving up.
    /// </summary>
    public static async Task<bool> IsIPv6BrokenAsync(string host, CancellationToken ct = default)
    {
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var v6 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetworkV6);
            var v4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (v6 is null || v4 is null) return false;

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(1.5));
            var v4Answers = AnswersAsync(v4, limit.Token);
            if (await AnswersAsync(v6, limit.Token).ConfigureAwait(false)) return false;
            return await v4Answers.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<bool> AnswersAsync(IPAddress address, CancellationToken ct)
    {
        try
        {
            using var socket = await OpenAsync(new IPEndPoint(address, 443), ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// The first of these to connect; the others are closed. Throws the last error if none do.
    /// Tests pass their own <paramref name="open"/>, because some networks answer for every address.
    /// </summary>
    public static async Task<Socket> RaceAsync(IReadOnlyList<IPEndPoint> endPoints, CancellationToken ct,
        Func<IPEndPoint, CancellationToken, Task<Socket>>? open = null)
    {
        open ??= OpenAsync;
        if (endPoints.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
        using var losers = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new List<Task<Socket>>();
        Exception? error = null;
        int next = 0;
        try
        {
            while (next < endPoints.Count || running.Count > 0)
            {
                if (next < endPoints.Count) running.Add(open(endPoints[next++], losers.Token));

                // Wait for a result; while there are more addresses, only for a moment.
                var waiting = new List<Task>(running);
                if (next < endPoints.Count) waiting.Add(Task.Delay(Stagger, losers.Token));
                if (await Task.WhenAny(waiting).ConfigureAwait(false) is not Task<Socket> done) continue;

                running.Remove(done);
                if (done.IsCompletedSuccessfully) return done.Result;
                ct.ThrowIfCancellationRequested();
                error = done.Exception?.InnerException ?? error;
            }
            throw error ?? new SocketException((int)SocketError.HostUnreachable);
        }
        finally
        {
            losers.Cancel();
            foreach (var task in running)
                _ = task.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        }
    }

    private static async Task<Socket> OpenAsync(IPEndPoint endPoint, CancellationToken ct)
    {
        var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endPoint, ct).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Alternates address families, keeping the system's order within each and its preferred one first.</summary>
    public static List<IPAddress> Interleave(IReadOnlyList<IPAddress> addresses)
    {
        if (addresses.Count == 0) return [];
        var preferred = addresses.Where(a => a.AddressFamily == addresses[0].AddressFamily).ToList();
        var other = addresses.Where(a => a.AddressFamily != addresses[0].AddressFamily).ToList();
        var result = new List<IPAddress>();
        for (int i = 0; i < Math.Max(preferred.Count, other.Count); i++)
        {
            if (i < preferred.Count) result.Add(preferred[i]);
            if (i < other.Count) result.Add(other[i]);
        }
        return result;
    }
}