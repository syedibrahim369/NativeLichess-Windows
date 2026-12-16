using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess;

public sealed partial class LichessClient
{
    /// <summary>The signed-in account (needs a token).</summary>
    public Task<User> AccountAsync(CancellationToken ct = default) => GetAsync<User>("/api/account", ct: ct);

    public Task<User> UserAsync(string username, CancellationToken ct = default) =>
        GetAsync<User>($"/api/user/{Uri.EscapeDataString(username)}", ct: ct);

    /// <summary>
    /// The permissions (scopes) the current token was given, from /api/token/test.
    /// Null when there is no token or Lichess does not know it.
    /// </summary>
    public async Task<HashSet<string>?> TokenScopesAsync(CancellationToken ct = default)
    {
        if (Token is not { Length: > 0 } token) return null;
        var request = MakeRequest("/api/token/test", HttpMethod.Post, authorized: false);
        request.Content = new StringContent(token, System.Text.Encoding.UTF8, "text/plain");
        var result = Decode<Dictionary<string, TokenInfo?>>(await SendAsync(request, ct).ConfigureAwait(false));
        return result.TryGetValue(token, out var info) && info is not null ? ParseScopes(info.Scopes) : null;
    }

    public static HashSet<string> ParseScopes(string? scopes) =>
        new((scopes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);

    /// <summary>Revokes the current token on Lichess (sign out).</summary>
    public Task RevokeTokenAsync(CancellationToken ct = default) =>
        SendAsync(MakeRequest("/api/token", HttpMethod.Delete), ct);
}
