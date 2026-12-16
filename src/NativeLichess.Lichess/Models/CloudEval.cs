namespace NativeLichess.Lichess.Models;

/// <summary>A cached Lichess cloud evaluation. Scores are from White's point of view.</summary>
public sealed record CloudEval(string? Fen, long? Knodes, int? Depth, List<CloudPv> Pvs);

/// <summary>One principal variation: space-separated UCI moves and its score (centipawns or mate in N).</summary>
public sealed record CloudPv(string Moves, int? Cp, int? Mate)
{
    public string[] UciMoves => Moves.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public string Label => EvalMath.Label(Cp, Mate);

    public double WhiteShare => EvalMath.WhiteShare(Cp, Mate);
}

/// <summary>Turns engine scores into what the eval bar and labels show, the way lichess.org does.</summary>
public static class EvalMath
{
    /// <summary>White's share of the eval bar, 0 to 1 (0.5 is equal), from Lichess's winning-chances curve.</summary>
    public static double WhiteShare(int? cp, int? mate)
    {
        if (mate is int m) return m > 0 ? 1 : 0;
        if (cp is not int c) return 0.5;
        double winning = 2 / (1 + Math.Exp(-0.00368208 * Math.Clamp(c, -1000, 1000))) - 1;
        return 0.5 + 0.5 * winning;
    }

    /// <summary>"+0.3", "-1.2", "0.0", "#3" or "#-2".</summary>
    public static string Label(int? cp, int? mate)
    {
        if (mate is int m) return $"#{m}";
        if (cp is not int c) return "–";
        double pawns = c / 100.0;
        string text = pawns.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        return pawns > 0 ? "+" + text : text == "-0.0" ? "0.0" : text;
    }
}
