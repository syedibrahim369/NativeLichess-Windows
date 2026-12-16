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

    private static string Describe(int? status, string message) => status switch
    {
        null => $"Could not reach lichess.org. {message}",
        401 => "Your Lichess session is no longer valid. Please sign in again.",
        429 => "Lichess is rate-limiting requests. Please wait a minute and try again.",
        _ => $"Lichess error {status}: {message}",
    };
}
