using System.Text.Json.Serialization;

namespace NativeLichess.Lichess.Models;

// Every field Lichess may leave out is nullable, so decoding stays resilient (as in the macOS app).

public sealed record LightUser(string? Id, string? Name, string? Title, bool? Online, bool? Patron)
{
    public string DisplayName => Name ?? Id ?? "?";
}

public sealed record Perf(int? Games, int? Rating, int? Rd, int? Prog, bool? Prov, int? Runs, int? Score);

public sealed record UserProfile(string? Bio, string? Flag, string? Location, string? RealName, int? FideRating, string? Links);

public sealed record UserCount(int? All, int? Rated, int? Win, int? Loss, int? Draw, int? Playing);

public sealed record PlayTime(long? Total, long? Tv);

public sealed record User(
    string Id,
    string Username,
    string? Title,
    Dictionary<string, Perf>? Perfs,
    long? CreatedAt,
    long? SeenAt,
    UserProfile? Profile,
    UserCount? Count,
    PlayTime? PlayTime,
    bool? Online,
    bool? Patron,
    bool? Disabled,
    bool? TosViolation,
    string? Playing,
    bool? Following = null,
    bool? Followable = null)
{
    /// <summary>"GM Magnus" style name.</summary>
    public string DisplayName => string.IsNullOrEmpty(Title) ? Username : $"{Title} {Username}";

    public Perf? PerfFor(string key) => Perfs is not null && Perfs.TryGetValue(key, out var p) ? p : null;
}

public sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string? TokenType,
    [property: JsonPropertyName("expires_in")] long? ExpiresIn);

/// <summary>One entry of /api/token/test: the token's scopes as a comma-separated list.</summary>
public sealed record TokenInfo(string? Scopes, string? UserId, long? Expires);
