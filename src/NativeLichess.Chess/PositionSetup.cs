using System.Text;

namespace NativeLichess.Chess;

/// <summary>
/// A position being set up by hand: pieces on squares, the side to move and castling rights. It can
/// hold positions that aren't legal yet (no kings, say); <see cref="Problem"/> says what's wrong.
/// </summary>
public sealed class PositionSetup
{
    private readonly Piece[] _board = new Piece[64];

    public Color SideToMove { get; set; } = Color.White;

    /// <summary>Castling rights asked for (only those the pieces allow end up in the FEN).</summary>
    public bool WhiteKingside { get; set; }
    public bool WhiteQueenside { get; set; }
    public bool BlackKingside { get; set; }
    public bool BlackQueenside { get; set; }

    public Piece this[int square]
    {
        get => _board[square];
        set => _board[square] = value;
    }

    public static PositionSetup Empty() => new();

    public static PositionSetup Start() => FromFen(Position.StartFen);

    /// <summary>Reads the pieces, side to move and castling from a FEN (the board part may be all there is).</summary>
    public static PositionSetup FromFen(string fen)
    {
        var setup = new PositionSetup();
        string[] parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new FenException("Empty FEN.");
        string[] ranks = parts[0].Split('/');
        if (ranks.Length != 8) throw new FenException("FEN board must have 8 ranks.");
        for (int i = 0; i < 8; i++)
        {
            int rank = 7 - i, file = 0;
            foreach (char ch in ranks[i])
            {
                if (ch is >= '1' and <= '8') file += ch - '0';
                else if (Piece.TryFromFenChar(ch, out var piece) && file < 8) setup._board[Squares.Make(file++, rank)] = piece;
                else throw new FenException($"Unexpected '{ch}' in FEN board.");
            }
            if (file != 8) throw new FenException($"Rank {rank + 1} does not have 8 squares.");
        }
        setup.SideToMove = parts.Length > 1 && parts[1] is "b" or "B" ? Color.Black : Color.White;
        string castling = parts.Length > 2 ? parts[2] : "-";
        setup.WhiteKingside = castling.Contains('K');
        setup.WhiteQueenside = castling.Contains('Q');
        setup.BlackKingside = castling.Contains('k');
        setup.BlackQueenside = castling.Contains('q');
        return setup;
    }

    public void Clear() => Array.Clear(_board);

    /// <summary>Whether the king and rook stand where castling to that side needs them.</summary>
    public bool CanCastle(Color color, bool kingside)
    {
        int rank = color == Color.White ? 0 : 7;
        return _board[Squares.Make(4, rank)] == new Piece(PieceType.King, color)
            && _board[Squares.Make(kingside ? 7 : 0, rank)] == new Piece(PieceType.Rook, color);
    }

    public string BoardFen()
    {
        var sb = new StringBuilder();
        for (int rank = 7; rank >= 0; rank--)
        {
            int empty = 0;
            for (int file = 0; file < 8; file++)
            {
                var p = _board[Squares.Make(file, rank)];
                if (p.IsEmpty) { empty++; continue; }
                if (empty > 0) { sb.Append(empty); empty = 0; }
                sb.Append(p.FenChar);
            }
            if (empty > 0) sb.Append(empty);
            if (rank > 0) sb.Append('/');
        }
        return sb.ToString();
    }

    /// <summary>The full FEN, with castling rights only where the king and rook are on their squares.</summary>
    public string ToFen()
    {
        var castling = new StringBuilder();
        if (WhiteKingside && CanCastle(Color.White, true)) castling.Append('K');
        if (WhiteQueenside && CanCastle(Color.White, false)) castling.Append('Q');
        if (BlackKingside && CanCastle(Color.Black, true)) castling.Append('k');
        if (BlackQueenside && CanCastle(Color.Black, false)) castling.Append('q');
        return $"{BoardFen()} {(SideToMove == Color.White ? 'w' : 'b')} {(castling.Length > 0 ? castling.ToString() : "-")} - 0 1";
    }

    private int Count(PieceType type, Color color) => _board.Count(p => p == new Piece(type, color));

    /// <summary>Why the position can't be played, or null when it's fine.</summary>
    public string? Problem()
    {
        foreach (var color in new[] { Color.White, Color.Black })
        {
            string name = color == Color.White ? "White" : "Black";
            int kings = Count(PieceType.King, color);
            if (kings == 0) return $"{name} needs a king.";
            if (kings > 1) return $"{name} has more than one king.";
            if (Count(PieceType.Pawn, color) > 8) return $"{name} has more than 8 pawns.";
            if (_board.Count(p => !p.IsEmpty && p.Color == color) > 16) return $"{name} has more than 16 pieces.";
        }
        for (int file = 0; file < 8; file++)
            if (_board[Squares.Make(file, 0)].Type == PieceType.Pawn || _board[Squares.Make(file, 7)].Type == PieceType.Pawn)
                return "Pawns can't stand on the first or last rank.";

        // The side that just moved can't be in check.
        string fen = ToFen();
        try
        {
            Position.FromFen(fen);
        }
        catch (FenException ex)
        {
            return ex.Message;
        }
        var other = Position.FromFen(fen.Replace(SideToMove == Color.White ? " w " : " b ", SideToMove == Color.White ? " b " : " w "));
        if (other.IsCheck)
            return $"{(SideToMove == Color.White ? "Black" : "White")} is in check, but it's {(SideToMove == Color.White ? "White" : "Black")}'s move.";
        return null;
    }

    /// <summary>The position, if it's legal.</summary>
    public Position? ToPosition() => Problem() is null ? Position.FromFen(ToFen()) : null;
}
