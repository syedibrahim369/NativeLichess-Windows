namespace NativeLichess.Chess;

public enum Color : byte
{
    White = 0,
    Black = 1,
}

public static class ColorExtensions
{
    public static Color Opposite(this Color color) => color == Color.White ? Color.Black : Color.White;

    public static string Name(this Color color) => color == Color.White ? "white" : "black";
}

public enum PieceType : byte
{
    None = 0,
    Pawn,
    Knight,
    Bishop,
    Rook,
    Queen,
    King,
}

public static class PieceTypeExtensions
{
    /// <summary>Lower-case letter used in FEN/UCI ('p', 'n', 'b', 'r', 'q', 'k').</summary>
    public static char Letter(this PieceType type) => type switch
    {
        PieceType.Pawn => 'p',
        PieceType.Knight => 'n',
        PieceType.Bishop => 'b',
        PieceType.Rook => 'r',
        PieceType.Queen => 'q',
        PieceType.King => 'k',
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>Upper-case letter used in SAN ('N', 'B', 'R', 'Q', 'K'); pawns have none.</summary>
    public static string SanLetter(this PieceType type) =>
        type == PieceType.Pawn ? "" : char.ToUpperInvariant(type.Letter()).ToString();

    public static PieceType FromLetter(char letter) => char.ToLowerInvariant(letter) switch
    {
        'p' => PieceType.Pawn,
        'n' => PieceType.Knight,
        'b' => PieceType.Bishop,
        'r' => PieceType.Rook,
        'q' => PieceType.Queen,
        'k' => PieceType.King,
        _ => PieceType.None,
    };
}

public readonly record struct Piece(PieceType Type, Color Color)
{
    public static readonly Piece Empty = default;

    public bool IsEmpty => Type == PieceType.None;

    public bool Is(PieceType type, Color color) => Type == type && Color == color;

    public char FenChar
    {
        get
        {
            char c = Type.Letter();
            return Color == Color.White ? char.ToUpperInvariant(c) : c;
        }
    }

    public static bool TryFromFenChar(char ch, out Piece piece)
    {
        var type = PieceTypeExtensions.FromLetter(ch);
        piece = type == PieceType.None ? Empty : new Piece(type, char.IsUpper(ch) ? Color.White : Color.Black);
        return type != PieceType.None;
    }

    public override string ToString() => IsEmpty ? "." : FenChar.ToString();
}

/// <summary>Squares are ints 0..63: a1 = 0, b1 = 1, ..., h8 = 63.</summary>
public static class Squares
{
    public const int None = -1;

    public static int File(int square) => square & 7;

    public static int Rank(int square) => square >> 3;

    public static int Make(int file, int rank) => rank * 8 + file;

    public static bool OnBoard(int file, int rank) => (uint)file < 8 && (uint)rank < 8;

    public static bool IsLight(int square) => ((File(square) + Rank(square)) & 1) == 1;

    public static string Name(int square) =>
        square is < 0 or > 63
            ? "-"
            : string.Create(2, square, static (span, sq) =>
            {
                span[0] = (char)('a' + File(sq));
                span[1] = (char)('1' + Rank(sq));
            });

    public static bool TryParse(ReadOnlySpan<char> text, out int square)
    {
        square = None;
        if (text.Length != 2) return false;
        int file = char.ToLowerInvariant(text[0]) - 'a';
        int rank = text[1] - '1';
        if (!OnBoard(file, rank)) return false;
        square = Make(file, rank);
        return true;
    }

    public static int Parse(string text) =>
        TryParse(text, out int sq) ? sq : throw new FormatException($"Invalid square '{text}'.");
}
