namespace NativeLichess.Chess;

public sealed partial class Position
{
    private static readonly int[][] KnightTargets = BuildJumpTable([(1, 2), (2, 1), (2, -1), (1, -2), (-1, -2), (-2, -1), (-2, 1), (-1, 2)]);
    private static readonly int[][] KingTargets = BuildJumpTable([(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)]);

    // Rays[square][direction] lists squares outward from the square. Directions 0-3 are orthogonal, 4-7 diagonal.
    private static readonly int[][][] Rays = BuildRays();

    private static readonly PieceType[] PromotionTypes = [PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight];

    [ThreadStatic] private static Piece[]? _scratch;

    /// <summary>All legal moves in this position (computed once, then cached).</summary>
    public IReadOnlyList<Move> LegalMoves => _legalMoves ??= GenerateLegalMoves();

    /// <summary>Legal moves of the piece standing on <paramref name="from"/>.</summary>
    public IEnumerable<Move> LegalMovesFrom(int from)
    {
        foreach (var m in LegalMoves)
            if (m.From == from) yield return m;
    }

    private List<Move> GenerateLegalMoves()
    {
        var pseudo = new List<Move>(48);
        GeneratePseudoLegal(pseudo);
        var legal = new List<Move>(pseudo.Count);
        foreach (var m in pseudo)
            if (LeavesKingSafe(m)) legal.Add(m);
        return legal;
    }

    private bool LeavesKingSafe(Move move)
    {
        var scratch = _scratch ??= new Piece[64];
        Array.Copy(_board, scratch, 64);
        ApplyToBoard(scratch, move);
        Color us = SideToMove;
        int king = _board[move.From].Type == PieceType.King ? move.To : _kings[(int)us];
        return !IsAttacked(scratch, king, us.Opposite());
    }

    private void GeneratePseudoLegal(List<Move> moves)
    {
        Color us = SideToMove;
        for (int sq = 0; sq < 64; sq++)
        {
            var piece = _board[sq];
            if (piece.IsEmpty || piece.Color != us) continue;
            switch (piece.Type)
            {
                case PieceType.Pawn:
                    GeneratePawnMoves(sq, us, moves);
                    break;
                case PieceType.Knight:
                    GenerateJumps(sq, us, KnightTargets[sq], moves);
                    break;
                case PieceType.Bishop:
                    GenerateSlides(sq, us, 4, 8, moves);
                    break;
                case PieceType.Rook:
                    GenerateSlides(sq, us, 0, 4, moves);
                    break;
                case PieceType.Queen:
                    GenerateSlides(sq, us, 0, 8, moves);
                    break;
                case PieceType.King:
                    GenerateJumps(sq, us, KingTargets[sq], moves);
                    GenerateCastling(sq, us, moves);
                    break;
            }
        }
    }

    private void GeneratePawnMoves(int from, Color us, List<Move> moves)
    {
        int forward = us == Color.White ? 8 : -8;
        int startRank = us == Color.White ? 1 : 6;
        int lastRank = us == Color.White ? 7 : 0;
        int file = Squares.File(from);

        int one = from + forward;
        if (_board[one].IsEmpty)
        {
            AddPawnMove(from, one, lastRank, moves);
            int two = one + forward;
            if (Squares.Rank(from) == startRank && _board[two].IsEmpty)
                moves.Add(new Move(from, two, Kind: MoveKind.DoublePush));
        }

        for (int df = -1; df <= 1; df += 2)
        {
            if ((uint)(file + df) >= 8) continue;
            int to = one + df;
            var target = _board[to];
            if (!target.IsEmpty && target.Color != us)
                AddPawnMove(from, to, lastRank, moves);
            else if (to == EnPassantSquare && target.IsEmpty)
            {
                int capturedSquare = Squares.Make(Squares.File(to), Squares.Rank(from));
                if (_board[capturedSquare].Is(PieceType.Pawn, us.Opposite()))
                    moves.Add(new Move(from, to, Kind: MoveKind.EnPassant));
            }
        }
    }

    private static void AddPawnMove(int from, int to, int lastRank, List<Move> moves)
    {
        if (Squares.Rank(to) == lastRank)
            foreach (var promo in PromotionTypes) moves.Add(new Move(from, to, promo));
        else
            moves.Add(new Move(from, to));
    }

    private void GenerateJumps(int from, Color us, int[] targets, List<Move> moves)
    {
        foreach (int to in targets)
        {
            var target = _board[to];
            if (target.IsEmpty || target.Color != us) moves.Add(new Move(from, to));
        }
    }

    private void GenerateSlides(int from, Color us, int firstDir, int endDir, List<Move> moves)
    {
        for (int dir = firstDir; dir < endDir; dir++)
        {
            foreach (int to in Rays[from][dir])
            {
                var target = _board[to];
                if (target.IsEmpty)
                {
                    moves.Add(new Move(from, to));
                    continue;
                }
                if (target.Color != us) moves.Add(new Move(from, to));
                break;
            }
        }
    }

    private void GenerateCastling(int king, Color us, List<Move> moves)
    {
        int backRank = us == Color.White ? 0 : 7;
        if (Squares.Rank(king) != backRank) return;
        Color them = us.Opposite();
        if (IsAttacked(_board, king, them)) return;

        for (int side = Kingside; side <= Queenside; side++)
        {
            int rook = _castleRooks[(int)us * 2 + side];
            if (rook < 0 || !_board[rook].Is(PieceType.Rook, us)) continue;

            int kingTo = Squares.Make(side == Kingside ? 6 : 2, backRank);
            int rookTo = Squares.Make(side == Kingside ? 5 : 3, backRank);

            // Every square either piece crosses or lands on must be empty, apart from the king and rook themselves.
            int lo = Math.Min(Math.Min(king, kingTo), Math.Min(rook, rookTo));
            int hi = Math.Max(Math.Max(king, kingTo), Math.Max(rook, rookTo));
            bool clear = true;
            for (int sq = lo; sq <= hi && clear; sq++)
                if (sq != king && sq != rook && !_board[sq].IsEmpty) clear = false;
            if (!clear) continue;

            // The king may not pass through an attacked square. (The destination is checked by the legality filter,
            // which also covers the Chess960 case where the moving rook was blocking an attack.)
            int step = kingTo > king ? 1 : -1;
            bool safe = true;
            if (kingTo != king)
                for (int sq = king + step; sq != kingTo && safe; sq += step)
                    if (IsAttacked(_board, sq, them)) safe = false;
            if (!safe) continue;

            moves.Add(new Move(king, kingTo, Kind: side == Kingside ? MoveKind.CastleKingside : MoveKind.CastleQueenside, RookFrom: rook));
        }
    }

    /// <summary>Is <paramref name="square"/> attacked by any piece of color <paramref name="by"/>?</summary>
    public bool IsAttackedBy(int square, Color by) => IsAttacked(_board, square, by);

    private static bool IsAttacked(Piece[] board, int square, Color by)
    {
        // Pawns attack diagonally forward, so look diagonally backward from the target square.
        int file = Squares.File(square);
        int pawnRank = Squares.Rank(square) + (by == Color.White ? -1 : 1);
        if ((uint)pawnRank < 8)
        {
            var pawn = new Piece(PieceType.Pawn, by);
            if (file > 0 && board[Squares.Make(file - 1, pawnRank)] == pawn) return true;
            if (file < 7 && board[Squares.Make(file + 1, pawnRank)] == pawn) return true;
        }

        var knight = new Piece(PieceType.Knight, by);
        foreach (int sq in KnightTargets[square])
            if (board[sq] == knight) return true;

        var king = new Piece(PieceType.King, by);
        foreach (int sq in KingTargets[square])
            if (board[sq] == king) return true;

        for (int dir = 0; dir < 8; dir++)
        {
            bool diagonal = dir >= 4;
            foreach (int sq in Rays[square][dir])
            {
                var p = board[sq];
                if (p.IsEmpty) continue;
                if (p.Color == by && (p.Type == PieceType.Queen || p.Type == (diagonal ? PieceType.Bishop : PieceType.Rook)))
                    return true;
                break;
            }
        }
        return false;
    }

    /// <summary>Does the piece on <paramref name="from"/> attack <paramref name="target"/>?</summary>
    public bool Attacks(int from, int target)
    {
        var p = _board[from];
        if (p.IsEmpty || from == target) return false;
        switch (p.Type)
        {
            case PieceType.Pawn:
                int dr = p.Color == Color.White ? 1 : -1;
                return Squares.Rank(target) - Squares.Rank(from) == dr && Math.Abs(Squares.File(target) - Squares.File(from)) == 1;
            case PieceType.Knight:
                return Array.IndexOf(KnightTargets[from], target) >= 0;
            case PieceType.King:
                return Array.IndexOf(KingTargets[from], target) >= 0;
        }
        int first = p.Type == PieceType.Bishop ? 4 : 0;
        int end = p.Type == PieceType.Rook ? 4 : 8;
        for (int dir = first; dir < end; dir++)
        {
            foreach (int sq in Rays[from][dir])
            {
                if (sq == target) return true;
                if (!_board[sq].IsEmpty) break;
            }
        }
        return false;
    }

    /// <summary>Squares of all pieces of color <paramref name="by"/> that attack <paramref name="square"/>.</summary>
    public List<int> Attackers(int square, Color by)
    {
        var result = new List<int>();
        for (int sq = 0; sq < 64; sq++)
            if (!_board[sq].IsEmpty && _board[sq].Color == by && Attacks(sq, square)) result.Add(sq);
        return result;
    }

    // ------------------------------------------------------------------ tables

    private static int[][] BuildJumpTable((int df, int dr)[] offsets)
    {
        var table = new int[64][];
        for (int sq = 0; sq < 64; sq++)
        {
            var list = new List<int>(8);
            foreach (var (df, dr) in offsets)
            {
                int f = Squares.File(sq) + df, r = Squares.Rank(sq) + dr;
                if (Squares.OnBoard(f, r)) list.Add(Squares.Make(f, r));
            }
            table[sq] = [.. list];
        }
        return table;
    }

    private static int[][][] BuildRays()
    {
        (int df, int dr)[] dirs = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
        var rays = new int[64][][];
        for (int sq = 0; sq < 64; sq++)
        {
            rays[sq] = new int[8][];
            for (int d = 0; d < 8; d++)
            {
                var list = new List<int>(7);
                int f = Squares.File(sq) + dirs[d].df, r = Squares.Rank(sq) + dirs[d].dr;
                while (Squares.OnBoard(f, r))
                {
                    list.Add(Squares.Make(f, r));
                    f += dirs[d].df;
                    r += dirs[d].dr;
                }
                rays[sq][d] = [.. list];
            }
        }
        return rays;
    }
}
