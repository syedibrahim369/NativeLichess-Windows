using NativeLichess.Chess;

namespace NativeLichess.Lichess.Files;

/// <summary>Text given to the analysis board (pasted or dropped): a FEN position or PGN.</summary>
public static class BoardImport
{
    /// <summary>The position, if the text is a FEN (one line, no PGN tags or move numbers).</summary>
    public static Position? Fen(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Contains('[') || text.Contains('.') || text.Contains('\n')) return null;
        return Position.TryFromFen(text, out var position) ? position : null;
    }

    /// <summary>Whether a dropped file is one the board can open: .pgn, or a .txt holding PGN.</summary>
    public static bool CanOpen(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".pgn" or ".txt";
}
