namespace NativeLichess.Lichess;

/// <summary>An error from Lichess (an HTTP status with its message) or from reaching it at all.</summary>
public sealed class LichessException : Exception
{
    public LichessException(int? statusCode, string message, Exception? inner = null)
        : base(Describe(statusCode, message), inner)
    {
        StatusCode = statusCode;
        ServerMessage = message;
    }

    /// <summary>The HTTP status, or null when Lichess could not be reached.</summary>
    public int? StatusCode { get; }

    public string ServerMessage { get; }

    public bool IsUnauthorized => StatusCode == 401;

    /// <summary>The token is valid but was not given the permission this request needs.</summary>
    public bool IsMissingScope => StatusCode == 403 && ServerMessage.Contains("Missing scope", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Lichess's own wording (e.g. "Not your turn") for ordinary refusals, or the full explanation
    /// for errors the user needs help with (offline, signed out, rate limit, missing permission).
    /// </summary>
    public string ShortMessage =>
        StatusCode is null or 401 or 429 || IsMissingScope || string.IsNullOrWhiteSpace(ServerMessage) ? Message : ServerMessage;

    public const string MissingScopeHelp =
        "Your Lichess token doesn't have permission for this. Sign out in Settings, then sign in again " +
        "with Lichess or with a new token created from the link there (it ticks every permission the app needs).";

    private static string Describe(int? status, string message) => status switch
    {
        null => $"Could not reach lichess.org. {message}",
        401 => "Your Lichess session is no longer valid. Please sign in again.",
        403 when message.Contains("Missing scope", StringComparison.OrdinalIgnoreCase) => MissingScopeHelp,
        429 => "Lichess is rate-limiting requests. Please wait a minute and try again.",
        _ => $"Lichess error {status}: {message}",
    };
}
