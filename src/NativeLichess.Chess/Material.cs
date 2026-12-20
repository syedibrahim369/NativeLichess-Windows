namespace NativeLichess.Chess;

/// <summary>
/// What each side has captured, and who is ahead on material, worked out from a position alone.
/// </summary>
/// <param name="CapturedByWhite">Black pieces no longer on the board, pawns first, queens last.</param>
/// <param name="CapturedByBlack">White pieces no longer on the board, pawns first, queens last.</param>
/// <param name="WhiteMaterial">White's material on the board (pawn 1, knight and bishop 3, rook 5, queen 9).</param>
/// <param name="BlackMaterial">Black's material on the board.</param>
public sealed record MaterialSummary(
    IReadOnlyList<PieceType> CapturedByWhite,
    IReadOnlyList<PieceType> CapturedByBlack,
    int WhiteMaterial,
    int BlackMaterial)
{
    /// <summary>The pieces <paramref name="color"/> has taken (the opponent's missing pieces).</summary>
    public IReadOnlyList<PieceType> CapturedBy(Color color) => color == Color.White ? CapturedByWhite : CapturedByBlack;

    /// <summary>How far <paramref name="color"/> is ahead on material: positive when ahead, 0 when level or behind.</summary>
    public int Lead(Color color) => Math.Max(0, color == Color.White ? WhiteMaterial - BlackMaterial : BlackMaterial - WhiteMaterial);
}

public static class Material
{
    private static readonly PieceType[] Order = [PieceType.Pawn, PieceType.Knight, PieceType.Bishop, PieceType.Rook, PieceType.Queen];

    /// <summary>The usual piece values: pawn 1, knight and bishop 3, rook 5, queen 9; the king counts 0.</summary>
    public static int Value(PieceType type) => type switch
    {
        PieceType.Pawn => 1,
        PieceType.Knight or PieceType.Bishop => 3,
        PieceType.Rook => 5,
        PieceType.Queen => 9,
        _ => 0,
    };

    /// <summary>How many of each piece a side starts with.</summary>
    public static int StartCount(PieceType type) => type switch
    {
        PieceType.Pawn => 8,
        PieceType.Knight or PieceType.Bishop or PieceType.Rook => 2,
        PieceType.Queen or PieceType.King => 1,
        _ => 0,
    };

    /// <summary>
    /// Compares the board with the starting set. A piece beyond the starting count (a second queen, a third
    /// knight) must have come from a promoted pawn, so it is taken off that side's missing pawns: a promotion
    /// is not shown as a captured pawn, and losing a promoted piece shows as the pawn it cost.
    /// </summary>
    public static MaterialSummary Of(Position position)
    {
        var counts = new int[2, 7];
        for (int square = 0; square < 64; square++)
        {
            var piece = position[square];
            if (!piece.IsEmpty) counts[(int)piece.Color, (int)piece.Type]++;
        }
        return new MaterialSummary(
            Missing(counts, Color.Black),
            Missing(counts, Color.White),
            Score(counts, Color.White),
            Score(counts, Color.Black));
    }

    private static List<PieceType> Missing(int[,] counts, Color color)
    {
        int side = (int)color;
        int promoted = 0;
        foreach (var type in Order)
            if (type != PieceType.Pawn) promoted += Math.Max(0, counts[side, (int)type] - StartCount(type));

        var missing = new List<PieceType>();
        foreach (var type in Order)
        {
            int count = type == PieceType.Pawn
                ? StartCount(type) - counts[side, (int)type] - promoted
                : StartCount(type) - counts[side, (int)type];
            for (int i = 0; i < count; i++) missing.Add(type);
        }
        return missing;
    }

    private static int Score(int[,] counts, Color color)
    {
        int total = 0;
        foreach (var type in Order) total += counts[(int)color, (int)type] * Value(type);
        return total;
    }
}
