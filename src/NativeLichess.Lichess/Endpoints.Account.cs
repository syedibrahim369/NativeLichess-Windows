using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>The signed-in account (needs a token).</summary>
    public Task<User> AccountAsync(CancellationToken ct = default) => GetAsync<User>("/api/account", ct: ct);

    public Task<User> UserAsync(string username, CancellationToken ct = default) =>
        GetAsync<User>($"/api/user/{Uri.EscapeDataString(username)}", ct: ct);

    /// <summary>Revokes the current token on Lichess (sign out).</summary>
    public Task RevokeTokenAsync(CancellationToken ct = default) =>
        SendAsync(MakeRequest("/api/token", HttpMethod.Delete), ct);
}
