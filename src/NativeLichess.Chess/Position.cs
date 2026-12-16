using System.Text;

namespace NativeLichess.Chess;

public sealed class FenException(string message) : FormatException(message);

/// <summary>
/// An immutable chess position. <see cref="Play"/> returns a new position.
/// Supports standard chess and Chess960 castling.
/// </summary>
public sealed partial class Position
{
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private const int Kingside = 0;
    private const int Queenside = 1;

    private readonly Piece[] _board;

    // Rook square for each castling right, or -1. Index = color * 2 + side (0 = kingside, 1 = queenside).
    private readonly int[] _castleRooks;

    private readonly int[] _kings;

    private List<Move>? _legalMoves;

    private Position(Piece[] board, int[] castleRooks, int[] kings)
    {
        _board = board;
        _castleRooks = castleRooks;
        _kings = kings;
    }

    public static Position Initial { get; } = FromFen(StartFen);

    public Color SideToMove { get; private set; }

    /// <summary>The square a pawn just skipped over, or -1. Set after every double push.</summary>
    public int EnPassantSquare { get; private set; } = Squares.None;

    public int HalfmoveClock { get; private set; }

    public int FullmoveNumber { get; private set; } = 1;

    public bool IsChess960 { get; private set; }

    public Piece this[int square] => _board[square];

    public Piece this[string square] => _board[Squares.Parse(square)];

    public int KingSquare(Color color) => _kings[(int)color];

    public bool CanCastle(Color color, bool kingside) =>
        _castleRooks[(int)color * 2 + (kingside ? Kingside : Queenside)] >= 0;

    // ------------------------------------------------------------------ FEN

    public static Position FromFen(string fen, bool chess960 = false)
    {
        ArgumentNullException.ThrowIfNull(fen);
        string[] parts = fen.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1) throw new FenException("Empty FEN.");

        var board = new Piece[64];
        string[] ranks = parts[0].Split('/');
        if (ranks.Length != 8) throw new FenException("FEN board must have 8 ranks.");
        for (int i = 0; i < 8; i++)
        {
            int rank = 7 - i;
            int file = 0;
            foreach (char ch in ranks[i])
            {
                if (ch is >= '1' and <= '8')
                {
                    file += ch - '0';
                }
                else if (Piece.TryFromFenChar(ch, out var piece))
                {
                    if (file > 7) throw new FenException($"Rank {rank + 1} is too long.");
                    board[Squares.Make(file, rank)] = piece;
                    file++;
                }
                else if (ch == '~')
                {
                    // Crazyhouse "promoted" marker: ignore.
                }
                else
                {
                    throw new FenException($"Unexpected '{ch}' in FEN board.");
                }
            }
            if (file != 8) throw new FenException($"Rank {rank + 1} does not have 8 squares.");
        }

        var kings = new[] { Squares.None, Squares.None };
        for (int sq = 0; sq < 64; sq++)
        {
            var p = board[sq];
            if (p.Type != PieceType.King) continue;
            if (kings[(int)p.Color] != Squares.None) throw new FenException("More than one king of a color.");
            kings[(int)p.Color] = sq;
        }
        if (kings[0] < 0 || kings[1] < 0) throw new FenException("Each side needs exactly one king.");

        var position = new Position(board, [-1, -1, -1, -1], kings) { IsChess960 = chess960 };

        position.SideToMove = parts.Length > 1 && parts[1] is "b" or "B" ? Color.Black : Color.White;
        if (parts.Length > 1 && parts[1] is not ("w" or "W" or "b" or "B"))
            throw new FenException($"Invalid side to move '{parts[1]}'.");

        if (parts.Length > 2 && parts[2] != "-") position.ParseCastling(parts[2]);

        if (parts.Length > 3 && parts[3] != "-")
        {
            if (!Squares.TryParse(parts[3], out int ep)) throw new FenException($"Invalid en passant square '{parts[3]}'.");
            int expectedRank = position.SideToMove == Color.White ? 5 : 2;
            if (Squares.Rank(ep) == expectedRank) position.EnPassantSquare = ep;
        }

        if (parts.Length > 4 && int.TryParse(parts[4], out int halfmove) && halfmove >= 0)
            position.HalfmoveClock = halfmove;
        if (parts.Length > 5 && int.TryParse(parts[5], out int fullmove) && fullmove > 0)
            position.FullmoveNumber = fullmove;

        // Castling that only makes sense in Chess960 (king off the e-file, rook off a/h) implies Chess960.
        for (int i = 0; i < 4; i++)
        {
            int rook = position._castleRooks[i];
            if (rook < 0) continue;
            int king = kings[i / 2];
            bool standard = Squares.File(king) == 4 && Squares.File(rook) == (i % 2 == Kingside ? 7 : 0);
            if (!standard) position.IsChess960 = true;
        }

        return position;
    }

    public static bool TryFromFen(string fen, out Position? position, bool chess960 = false)
    {
        try
        {
            position = FromFen(fen, chess960);
            return true;
        }
        catch (FormatException)
        {
            position = null;
            return false;
        }
    }

    private void ParseCastling(string field)
    {
        foreach (char ch in field)
        {
            Color color = char.IsUpper(ch) ? Color.White : Color.Black;
            int backRank = color == Color.White ? 0 : 7;
            int king = _kings[(int)color];
            if (Squares.Rank(king) != backRank) continue;
            int kingFile = Squares.File(king);
            var rook = new Piece(PieceType.Rook, color);
            char lower = char.ToLowerInvariant(ch);

            int rookSquare = Squares.None;
            if (lower == 'k')
            {
                for (int f = 7; f > kingFile; f--)
                    if (_board[Squares.Make(f, backRank)] == rook) { rookSquare = Squares.Make(f, backRank); break; }
            }
            else if (lower == 'q')
            {
                for (int f = 0; f < kingFile; f++)
                    if (_board[Squares.Make(f, backRank)] == rook) { rookSquare = Squares.Make(f, backRank); break; }
            }
            else if (lower is >= 'a' and <= 'h')
            {
                int sq = Squares.Make(lower - 'a', backRank);
                if (_board[sq] == rook) rookSquare = sq;
            }
            else
            {
                throw new FenException($"Invalid castling character '{ch}'.");
            }

            if (rookSquare < 0) continue;
            int side = Squares.File(rookSquare) > kingFile ? Kingside : Queenside;
            _castleRooks[(int)color * 2 + side] = rookSquare;
        }
    }

    public string ToFen() => $"{BoardFen()} {(SideToMove == Color.White ? 'w' : 'b')} {CastlingFen()} {EnPassantFen()} {HalfmoveClock} {FullmoveNumber}";

    /// <summary>Identifies the position for repetition: board, side, castling rights and a usable en passant.</summary>
    public string RepetitionKey => $"{BoardFen()} {(SideToMove == Color.White ? 'w' : 'b')} {CastlingFen()} {EnPassantFen()}";

    public string BoardFen()
    {
        var sb = new StringBuilder(72);
        for (int rank = 7; rank >= 0; rank--)
        {
            int empty = 0;
            for (int file = 0; file < 8; file++)
            {
                var p = _board[Squares.Make(file, rank)];
                if (p.IsEmpty) { empty++; continue; }
                if (empty > 0) { sb.Append((char)('0' + empty)); empty = 0; }
                sb.Append(p.FenChar);
            }
            if (empty > 0) sb.Append((char)('0' + empty));
            if (rank > 0) sb.Append('/');
        }
        return sb.ToString();
    }

    private string CastlingFen()
    {
        var sb = new StringBuilder(4);
        foreach (var color in new[] { Color.White, Color.Black })
        {
            for (int side = Kingside; side <= Queenside; side++)
            {
                int rook = _castleRooks[(int)color * 2 + side];
                if (rook < 0) continue;
                char c = IsOutermostRook(color, rook, side)
                    ? (side == Kingside ? 'k' : 'q')
                    : (char)('a' + Squares.File(rook));
                sb.Append(color == Color.White ? char.ToUpperInvariant(c) : c);
            }
        }
        return sb.Length == 0 ? "-" : sb.ToString();
    }

    private bool IsOutermostRook(Color color, int rookSquare, int side)
    {
        var rook = new Piece(PieceType.Rook, color);
        int rank = Squares.Rank(rookSquare);
        int file = Squares.File(rookSquare);
        if (side == Kingside)
        {
            for (int f = file + 1; f < 8; f++) if (_board[Squares.Make(f, rank)] == rook) return false;
        }
        else
        {
            for (int f = file - 1; f >= 0; f--) if (_board[Squares.Make(f, rank)] == rook) return false;
        }
        return true;
    }

    /// <summary>The en passant square, but only when an en passant capture is actually legal.</summary>
    private string EnPassantFen()
    {
        if (EnPassantSquare < 0) return "-";
        foreach (var m in LegalMoves)
            if (m.Kind == MoveKind.EnPassant) return Squares.Name(EnPassantSquare);
        return "-";
    }

    public override string ToString() => ToFen();

    // ------------------------------------------------------------------ playing moves

    /// <summary>Plays a legal move and returns the resulting position. Throws if the move is illegal.</summary>
    public Position Play(Move move)
    {
        if (!IsLegal(move)) throw new InvalidOperationException($"Illegal move {move.ToUci(IsChess960)} in {ToFen()}.");
        return PlayUnchecked(move);
    }

    public bool IsLegal(Move move)
    {
        foreach (var m in LegalMoves)
            if (m == move) return true;
        return false;
    }

    private Position PlayUnchecked(Move move)
    {
        var board = (Piece[])_board.Clone();
        var castleRooks = (int[])_castleRooks.Clone();
        var kings = (int[])_kings.Clone();
        Color us = SideToMove;
        var piece = board[move.From];
        bool capture = IsCapture(move);

        ApplyToBoard(board, move);

        if (piece.Type == PieceType.King)
        {
            kings[(int)us] = move.To;
            castleRooks[(int)us * 2 + Kingside] = Squares.None;
            castleRooks[(int)us * 2 + Queenside] = Squares.None;
        }
        for (int i = 0; i < 4; i++)
        {
            int rook = castleRooks[i];
            if (rook >= 0 && (rook == move.From || rook == move.To)) castleRooks[i] = Squares.None;
        }

        return new Position(board, castleRooks, kings)
        {
            SideToMove = us.Opposite(),
            EnPassantSquare = move.Kind == MoveKind.DoublePush ? (move.From + move.To) / 2 : Squares.None,
            HalfmoveClock = piece.Type == PieceType.Pawn || capture ? 0 : HalfmoveClock + 1,
            FullmoveNumber = us == Color.Black ? FullmoveNumber + 1 : FullmoveNumber,
            IsChess960 = IsChess960,
        };
    }

    private static void ApplyToBoard(Piece[] board, Move move)
    {
        var piece = board[move.From];
        switch (move.Kind)
        {
            case MoveKind.CastleKingside:
            case MoveKind.CastleQueenside:
                var rook = board[move.RookFrom];
                board[move.From] = Piece.Empty;
                board[move.RookFrom] = Piece.Empty;
                board[move.To] = piece;
                board[move.RookTo] = rook;
                break;
            case MoveKind.EnPassant:
                board[move.To] = piece;
                board[move.From] = Piece.Empty;
                board[Squares.Make(Squares.File(move.To), Squares.Rank(move.From))] = Piece.Empty;
                break;
            default:
                board[move.To] = move.IsPromotion ? new Piece(move.Promotion, piece.Color) : piece;
                board[move.From] = Piece.Empty;
                break;
        }
    }

    public bool IsCapture(Move move) =>
        move.Kind == MoveKind.EnPassant || (!move.IsCastle && !_board[move.To].IsEmpty);

    /// <summary>The piece captured by a move, if any.</summary>
    public Piece CapturedPiece(Move move) =>
        move.Kind == MoveKind.EnPassant
            ? new Piece(PieceType.Pawn, SideToMove.Opposite())
            : move.IsCastle ? Piece.Empty : _board[move.To];

    // ------------------------------------------------------------------ status

    public bool IsCheck => IsAttacked(_board, _kings[(int)SideToMove], SideToMove.Opposite());

    public bool IsCheckmate => IsCheck && LegalMoves.Count == 0;

    public bool IsStalemate => !IsCheck && LegalMoves.Count == 0;

    /// <summary>
    /// True when neither side can possibly checkmate: bare kings, a single minor piece,
    /// or only bishops that all stand on the same color.
    /// </summary>
    public bool IsInsufficientMaterial
    {
        get
        {
            int knights = 0, bishops = 0;
            bool lightBishop = false, darkBishop = false;
            for (int sq = 0; sq < 64; sq++)
            {
                switch (_board[sq].Type)
                {
                    case PieceType.None or PieceType.King:
                        break;
                    case PieceType.Knight:
                        knights++;
                        break;
                    case PieceType.Bishop:
                        bishops++;
                        if (Squares.IsLight(sq)) lightBishop = true; else darkBishop = true;
                        break;
                    default:
                        return false;
                }
            }
            if (knights + bishops <= 1) return true;
            return knights == 0 && !(lightBishop && darkBishop);
        }
    }

    /// <summary>Material count per side in pawns (P=1, N=B=3, R=5, Q=9).</summary>
    public int Material(Color color)
    {
        int total = 0;
        foreach (var p in _board)
        {
            if (p.IsEmpty || p.Color != color) continue;
            total += p.Type switch
            {
                PieceType.Pawn => 1,
                PieceType.Knight or PieceType.Bishop => 3,
                PieceType.Rook => 5,
                PieceType.Queen => 9,
                _ => 0,
            };
        }
        return total;
    }
}
