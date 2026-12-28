using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NativeLichess.Lichess;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class DualStackConnectorTests
{
    /// <summary>Never answers, thanks to <see cref="Open"/>: a real unused address can still get an answer from the network.</summary>
    private static readonly IPEndPoint Silent = new(IPAddress.Parse("192.0.2.1"), 443);

    private static async Task<Socket> Open(IPEndPoint endPoint, CancellationToken ct)
    {
        if (endPoint.Equals(Silent)) await Task.Delay(Timeout.Infinite, ct);
        var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(endPoint, ct);
        return socket;
    }

    [Fact]
    public async Task AnAddressThatNeverAnswersDoesNotHoldUpOneThatDoes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var watch = Stopwatch.StartNew();
            using var socket = await DualStackConnector.RaceAsync([Silent, Silent, (IPEndPoint)listener.LocalEndpoint], CancellationToken.None, Open);
            Assert.True(socket.Connected);
            Assert.Equal(listener.LocalEndpoint, socket.RemoteEndPoint);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task FailsWhenNoAddressConnects()
    {
        await Assert.ThrowsAsync<SocketException>(() => DualStackConnector.RaceAsync([], CancellationToken.None));

        // A port that was just closed refuses the connection.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closed = (IPEndPoint)listener.LocalEndpoint;
        listener.Stop();
        await Assert.ThrowsAsync<SocketException>(() => DualStackConnector.RaceAsync([closed], CancellationToken.None));
    }

    [Fact]
    public async Task CancellingStopsTheRace()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DualStackConnector.RaceAsync([Silent], cancel.Token, Open));
    }

    [Fact]
    public void AddressesAlternateBetweenFamilies()
    {
        var a = IPAddress.Parse("2001:db8::1");
        var b = IPAddress.Parse("2001:db8::2");
        var c = IPAddress.Parse("192.0.2.1");
        Assert.Equal([a, c, b], DualStackConnector.Interleave([a, b, c]));
        Assert.Equal([c], DualStackConnector.Interleave([c]));
        Assert.Empty(DualStackConnector.Interleave([]));
    }
}