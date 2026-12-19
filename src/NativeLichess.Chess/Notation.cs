using System.Text;
using System.Text.RegularExpressions;

namespace NativeLichess.Chess;

public sealed partial class Position
{
    [GeneratedRegex(@"^([NBRQK])?([a-h])?([1-8])?(x|:)?([a-h][1-8])(?:=?([NBRQnbrq]))?$")]
    private static partial Regex SanPattern();

    // ------------------------------------------------------------------ SAN

    /// <summary>
    /// A line of UCI moves written as numbered SAN ("12... Nc6 13. Nf3"), stopping at
    /// <paramref name="limit"/> moves or at the first move that is not legal.
    /// </summary>
    public string SanLine(IEnumerable<string> uciMoves, int limit = int.MaxValue)
    {
        var text = new StringBuilder();
        var position = this;
        int count = 0;
        foreach (string uci in uciMoves)
        {
            if (count == limit || position.ParseUci(uci) is not Move move) break;
            if (text.Length > 0) text.Append(' ');
            if (position.SideToMove == Color.White) text.Append(position.FullmoveNumber).Append(". ");
            else if (count == 0) text.Append(position.FullmoveNumber).Append("... ");
            text.Append(position.ToSan(move));
            position = position.Play(move);
            count++;
        }
        return text.ToString();
    }

    /// <summary>Standard algebraic notation for a legal move, including '+' or '#'.</summary>
    public string ToSan(Move move)
    {
        var sb = new StringBuilder(8);
        sb.Append(ToSanWithoutSuffix(move));
        var after = PlayUnchecked(move);
        if (after.IsCheck) sb.Append(after.LegalMoves.Count == 0 ? '#' : '+');
        return sb.ToString();
    }

    private string ToSanWithoutSuffix(Move move)
    {
        if (move.Kind == MoveKind.CastleKingside) return "O-O";
        if (move.Kind == MoveKind.CastleQueenside) return "O-O-O";

        var piece = _board[move.From];
        bool capture = IsCapture(move);
        var sb = new StringBuilder(7);

        if (piece.Type == PieceType.Pawn)
        {
            if (capture) sb.Append((char)('a' + Squares.File(move.From))).Append('x');
            sb.Append(Squares.Name(move.To));
            if (move.IsPromotion) sb.Append('=').Append(move.Promotion.SanLetter());
            return sb.ToString();
        }

        sb.Append(piece.Type.SanLetter());

        // Disambiguate when another piece of the same kind can reach the same square.
        bool ambiguous = false, sameFile = false, sameRank = false;
        foreach (var other in LegalMoves)
        {
            if (other.To != move.To || other.From == move.From || other.IsCastle) continue;
            if (_board[other.From].Type != piece.Type) continue;
            ambiguous = true;
            if (Squares.File(other.From) == Squares.File(move.From)) sameFile = true;
            if (Squares.Rank(other.From) == Squares.Rank(move.From)) sameRank = true;
        }
        if (ambiguous)
        {
            if (!sameFile) sb.Append((char)('a' + Squares.File(move.From)));
            else if (!sameRank) sb.Append((char)('1' + Squares.Rank(move.From)));
            else sb.Append(Squares.Name(move.From));
        }

        if (capture) sb.Append('x');
        sb.Append(Squares.Name(move.To));
        return sb.ToString();
    }

    /// <summary>Parses SAN (tolerant of '0-0', missing '=', extra disambiguation and annotations).</summary>
    public Move? ParseSan(string san)
    {
        if (string.IsNullOrWhiteSpace(san)) return null;
        string s = san.Trim().TrimEnd('+', '#', '!', '?');
        s = s.Replace("e.p.", "").Trim();

        string castle = s.Replace('0', 'O');
        if (castle is "O-O" or "O-O-O")
        {
            var kind = castle == "O-O" ? MoveKind.CastleKingside : MoveKind.CastleQueenside;
            foreach (var m in LegalMoves)
                if (m.Kind == kind) return m;
            return null;
        }

        var match = SanPattern().Match(s);
        if (!match.Success) return null;

        var type = match.Groups[1].Success ? PieceTypeExtensions.FromLetter(match.Groups[1].Value[0]) : PieceType.Pawn;
        int fromFile = match.Groups[2].Success ? match.Groups[2].Value[0] - 'a' : -1;
        int fromRank = match.Groups[3].Success ? match.Groups[3].Value[0] - '1' : -1;
        int to = Squares.Parse(match.Groups[5].Value);
        var promotion = match.Groups[6].Success ? PieceTypeExtensions.FromLetter(match.Groups[6].Value[0]) : PieceType.None;

        Move? found = null;
        foreach (var m in LegalMoves)
        {
            if (m.To != to || m.IsCastle) continue;
            if (_board[m.From].Type != type) continue;
            if (fromFile >= 0 && Squares.File(m.From) != fromFile) continue;
            if (fromRank >= 0 && Squares.Rank(m.From) != fromRank) continue;
            if (m.Promotion != promotion) continue;
            if (found is not null) return null; // ambiguous
            found = m;
        }
        return found;
    }

    // ------------------------------------------------------------------ UCI

    /// <summary>
    /// Reads a move as a person types it: SAN with or without + # ! ?, castling with zeros
    /// ("0-0") or no dashes, a lower-case piece letter ("nf3"), or UCI ("g1f3"). Null if not legal.
    /// </summary>
    public Move? ParseTyped(string text)
    {
        string t = text.Trim().TrimEnd('+', '#', '!', '?');
        if (t.Length == 0) return null;
        string castle = t.ToUpperInvariant().Replace('0', 'O');
        if (castle is "O-O" or "OO") t = "O-O";
        else if (castle is "O-O-O" or "OOO") t = "O-O-O";
        if (ParseSan(t) is Move san) return san;
        if (t.Length > 2 && "nrqk".Contains(t[0]) && ParseSan(char.ToUpperInvariant(t[0]) + t[1..]) is Move fixedCase) return fixedCase;
        // "b" is ambiguous (bishop or b-file pawn): only read it as a bishop if no pawn move matched.
        if (t.Length > 2 && t[0] == 'b' && ParseSan("B" + t[1..]) is Move bishop) return bishop;
        return ParseUci(t.ToLowerInvariant());
    }
    /// <summary>
    /// Parses a UCI move. Castling is accepted as king-to-destination (e1g1) in standard chess
    /// and as king-takes-rook (e1h1) in both standard chess and Chess960.
    /// </summary>
    public Move? ParseUci(string uci)
    {
        if (string.IsNullOrWhiteSpace(uci) || uci.Length is < 4 or > 5) return null;
        if (!Squares.TryParse(uci.AsSpan(0, 2), out int from) || !Squares.TryParse(uci.AsSpan(2, 2), out int to)) return null;
        var promotion = uci.Length == 5 ? PieceTypeExtensions.FromLetter(uci[4]) : PieceType.None;
        if (uci.Length == 5 && promotion is PieceType.None or PieceType.Pawn) return null;

        foreach (var m in LegalMoves)
        {
            if (m.From != from) continue;
            if (m.IsCastle)
            {
                if (to == m.RookFrom || (!IsChess960 && to == m.To)) return m;
                continue;
            }
            if (m.To == to && m.Promotion == promotion) return m;
        }
        return null;
    }

    /// <summary>
    /// Finds the move a user meant by picking up a piece on <paramref name="from"/> and dropping it on
    /// <paramref name="to"/>. Dropping the king on its castling square or onto its own rook castles.
    /// Returns every candidate (several when it is a promotion).
    /// </summary>
    public List<Move> MovesBetween(int from, int to)
    {
        var result = new List<Move>(4);
        foreach (var m in LegalMoves)
        {
            if (m.From != from) continue;
            if (m.IsCastle ? (m.To == to || m.RookFrom == to) : m.To == to) result.Add(m);
        }
        // Chess960: when the king could also step normally onto its castling square, a drop there is the
        // normal move; castling then needs a drop on the rook.
        if (result.Count > 1 && result.Exists(m => !m.IsCastle))
            result.RemoveAll(m => m.IsCastle && m.RookFrom != to);
        return result;
    }

    // ------------------------------------------------------------------ perft

    /// <summary>Counts leaf nodes of the legal move tree to <paramref name="depth"/> (for testing the move generator).</summary>
    public long Perft(int depth)
    {
        if (depth <= 0) return 1;
        var moves = LegalMoves;
        if (depth == 1) return moves.Count;
        long nodes = 0;
        foreach (var m in moves) nodes += PlayUnchecked(m).Perft(depth - 1);
        return nodes;
    }
}
