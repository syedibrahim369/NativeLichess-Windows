namespace NativeLichess.Chess;

public enum MoveKind : byte
{
    Normal,
    DoublePush,
    EnPassant,
    CastleKingside,
    CastleQueenside,
}

/// <summary>
/// A move. For castling, <see cref="To"/> is the king's destination (g- or c-file) and
/// <see cref="RookFrom"/> is the castling rook's square, so Chess960 is handled the same way.
/// </summary>
public readonly record struct Move(
    int From,
    int To,
    PieceType Promotion = PieceType.None,
    MoveKind Kind = MoveKind.Normal,
    int RookFrom = Squares.None)
{
    public bool IsCastle => Kind is MoveKind.CastleKingside or MoveKind.CastleQueenside;

    public bool IsPromotion => Promotion != PieceType.None;

    /// <summary>The square the rook ends on when castling.</summary>
    public int RookTo => Kind switch
    {
        MoveKind.CastleKingside => Squares.Make(5, Squares.Rank(From)),
        MoveKind.CastleQueenside => Squares.Make(3, Squares.Rank(From)),
        _ => Squares.None,
    };

    /// <summary>
    /// UCI notation. Standard chess castles as king-to-destination (e1g1);
    /// Chess960 castles as king-takes-rook (e1h1), as engines and Lichess expect.
    /// </summary>
    public string ToUci(bool chess960 = false)
    {
        int to = IsCastle && chess960 ? RookFrom : To;
        string uci = Squares.Name(From) + Squares.Name(to);
        return IsPromotion ? uci + Promotion.Letter() : uci;
    }

    public override string ToString() => ToUci();
}
