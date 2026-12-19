using System.Security.Cryptography;
using System.Text;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess.OAuth;

/// <summary>
/// Lichess OAuth with PKCE. Lichess needs no app registration or client secret:
/// any client id works, and the redirect can be a loopback address (RFC 8252).
/// </summary>
public static class LichessOAuth
{
    public const string ClientId = "native-lichess-windows";

    /// <summary>The macOS app's scopes, plus friends, messages, arenas and studies.</summary>
    public static readonly string[] Scopes =
        ["preference:read", "challenge:read", "challenge:write", "board:play", "puzzle:read", "puzzle:write",
         "follow:read", "follow:write", "msg:write", "tournament:write", "study:read"];

    private const string Unreserved = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    public static string RandomString(int length) => RandomNumberGenerator.GetString(Unreserved, length);

    /// <summary>S256 code challenge: base64url(SHA-256(verifier)).</summary>
    public static string ChallengeFor(string verifier) =>
        Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static Uri AuthorizationUrl(string redirectUri, string codeChallenge, string state) =>
        new(LichessClient.BaseUri, "/oauth?" + LichessClient.FormEncode(
        [
            new("response_type", "code"),
            new("client_id", ClientId),
            new("redirect_uri", redirectUri),
            new("code_challenge_method", "S256"),
            new("code_challenge", codeChallenge),
            new("scope", string.Join(' ', Scopes)),
            new("state", state),
        ]));

    /// <summary>Exchanges the authorization code for an access token.</summary>
    public static async Task<string> ExchangeCodeAsync(LichessClient client, string code, string verifier, string redirectUri, CancellationToken ct = default)
    {
        var request = client.MakeRequest("/api/token", HttpMethod.Post, authorized: false, form:
        [
            new("grant_type", "authorization_code"),
            new("code", code),
            new("code_verifier", verifier),
            new("redirect_uri", redirectUri),
            new("client_id", ClientId),
        ]);
        var response = LichessClient.Decode<TokenResponse>(await client.SendAsync(request, ct).ConfigureAwait(false));
        return response.AccessToken;
    }

    /// <summary>Lichess page that creates a personal API token with these scopes already ticked.</summary>
    public static Uri PersonalTokenUrl()
    {
        var pairs = Scopes.Select(s => new KeyValuePair<string, string>("scopes[]", s)).ToList();
        pairs.Add(new("description", "NativeLichess for Windows"));
        return new Uri(LichessClient.BaseUri, "/account/oauth/token/create?" + LichessClient.FormEncode(pairs));
    }
}
