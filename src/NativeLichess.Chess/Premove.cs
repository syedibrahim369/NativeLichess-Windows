namespace NativeLichess.Chess;

public sealed partial class Position
{
    /// <summary>
    /// Squares the piece on <paramref name="from"/> could be premoved to while the opponent is
    /// thinking. This is geometric, like on lichess.org: sliders ignore blockers and pawns may
    /// always premove diagonally, because the position will change before the premove is played.
    /// Whether it is legal is checked once it is actually our turn.
    /// </summary>
    public List<int> PremoveDestinations(int from)
    {
        var result = new List<int>();
        var piece = _board[from];
        if (piece.IsEmpty) return result;

        Color color = piece.Color;
        int file = Squares.File(from), rank = Squares.Rank(from);
        switch (piece.Type)
        {
            case PieceType.Pawn:
                int dir = color == Color.White ? 1 : -1;
                int startRank = color == Color.White ? 1 : 6;
                AddIfOnBoard(result, file, rank + dir);
                if (rank == startRank) AddIfOnBoard(result, file, rank + 2 * dir);
                AddIfOnBoard(result, file - 1, rank + dir);
                AddIfOnBoard(result, file + 1, rank + dir);
                break;
            case PieceType.Knight:
                result.AddRange(KnightTargets[from]);
                break;
            case PieceType.King:
                result.AddRange(KingTargets[from]);
                for (int side = Kingside; side <= Queenside; side++)
                {
                    int rook = _castleRooks[(int)color * 2 + side];
                    if (rook < 0) continue;
                    int kingTo = Squares.Make(side == Kingside ? 6 : 2, rank);
                    if (kingTo != from && !result.Contains(kingTo)) result.Add(kingTo);
                    if (!result.Contains(rook)) result.Add(rook);
                }
                break;
            default:
                int first = piece.Type == PieceType.Bishop ? 4 : 0;
                int end = piece.Type == PieceType.Rook ? 4 : 8;
                for (int d = first; d < end; d++) result.AddRange(Rays[from][d]);
                break;
        }

        // Squares holding our own pieces stay in the list: that piece may be captured before our turn.
        return result;
    }

    private static void AddIfOnBoard(List<int> list, int file, int rank)
    {
        if (Squares.OnBoard(file, rank)) list.Add(Squares.Make(file, rank));
    }

    /// <summary>
    /// Turns a premove (from, to, promotion) into a legal move in this position, or null if it is
    /// no longer legal and should be dropped.
    /// </summary>
    public Move? ResolvePremove(int from, int to, PieceType promotion = PieceType.None)
    {
        var candidates = MovesBetween(from, to);
        if (candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];
        var wanted = promotion == PieceType.None ? PieceType.Queen : promotion;
        return candidates.Find(m => m.Promotion == wanted);
    }
}
