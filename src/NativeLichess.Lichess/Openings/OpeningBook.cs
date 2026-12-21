using NativeLichess.Chess;

namespace NativeLichess.Lichess.Openings;

/// <summary>A named opening: "C50", "Italian Game: Giuoco Piano".</summary>
public sealed record Opening(string Eco, string Name)
{
    /// <summary>The opening without its variation: "Italian Game".</summary>
    public string Family => Name.Split(':')[0].Trim();

    /// <summary>The variation, if the name has one: "Giuoco Piano".</summary>
    public string? Variation => Name.Contains(':') ? Name[(Name.IndexOf(':') + 1)..].Trim() : null;

    public override string ToString() => $"{Eco} {Name}";
}

/// <summary>
/// Names openings from Lichess's opening list (bundled, about 3,500 names). Positions are matched rather
/// than move orders, so a transposition into a known opening is named too.
/// </summary>
public static class OpeningBook
{
    private static readonly Lazy<IReadOnlyDictionary<string, Opening>> Book = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>How many positions have a name.</summary>
    public static int Count => Book.Value.Count;

    /// <summary>Loads the list in the background, so the first lookup doesn't wait for it.</summary>
    public static Task WarmUpAsync() => Task.Run(() => _ = Book.Value);

    /// <summary>The opening this exact position is known as, if any.</summary>
    public static Opening? Lookup(Position position) =>
        position.IsChess960 ? null : Book.Value.GetValueOrDefault(position.RepetitionKey);

    /// <summary>
    /// The opening of a game up to <paramref name="ply"/>: the last named position on the way there, so
    /// it keeps its name once the players leave the book. Null when no position had one, and for Chess960.
    /// </summary>
    public static Opening? ForGame(Game game, int? ply = null)
    {
        int last = Math.Clamp(ply ?? game.PlyCount, 0, game.PlyCount);
        if (game.Positions[0].IsChess960) return null;
        for (int i = last; i >= 0; i--)
            if (Lookup(game.Positions[i]) is Opening opening) return opening;
        return null;
    }

    private static IReadOnlyDictionary<string, Opening> Load()
    {
        var book = new Dictionary<string, Opening>(4096);
        var assembly = typeof(OpeningBook).Assembly;
        foreach (string file in new[] { "a", "b", "c", "d", "e" })
        {
            using var stream = assembly.GetManifestResourceStream($"Openings.{file}.tsv");
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            reader.ReadLine(); // eco, name, pgn
            while (reader.ReadLine() is string line)
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 3 || Play(parts[2]) is not Position position) continue;
                // A later, longer line can reach the same position by another order: keep the first name,
                // which the list gives for the main move order.
                book.TryAdd(position.RepetitionKey, new Opening(parts[0], parts[1]));
            }
        }
        return book;
    }

    /// <summary>The position after "1. e4 e5 2. Nf3", or null if a move can't be read.</summary>
    internal static Position? Play(string moves)
    {
        var position = Position.Initial;
        foreach (string token in moves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (char.IsDigit(token[0])) continue; // "1." or "12..."
            if (position.ParseSan(token) is not Move move) return null;
            position = position.Play(move);
        }
        return position;
    }
}
