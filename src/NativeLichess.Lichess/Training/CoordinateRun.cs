using NativeLichess.Chess;

namespace NativeLichess.Lichess.Training;

public enum CoordinateMode
{
    /// <summary>A square's name is shown; click that square.</summary>
    FindSquare,
    /// <summary>A square is highlighted; type or pick its name.</summary>
    NameSquare,
}

/// <summary>
/// One timed coordinates run: name as many squares as you can before the time runs out. A wrong
/// answer costs nothing but the time it took, and is counted.
/// </summary>
public sealed class CoordinateRun
{
    private readonly Random _random;
    private readonly DateTimeOffset _started;

    public CoordinateRun(CoordinateMode mode, TimeSpan duration, DateTimeOffset now, Random? random = null)
    {
        Mode = mode;
        Duration = duration;
        _started = now;
        _random = random ?? Random.Shared;
        Target = NextSquare(-1);
        Upcoming = NextSquare(Target);
    }

    public CoordinateMode Mode { get; }

    public TimeSpan Duration { get; }

    /// <summary>The square to find or name now.</summary>
    public int Target { get; private set; }

    /// <summary>The one after it (shown faded, as on Lichess).</summary>
    public int Upcoming { get; private set; }

    public int Score { get; private set; }

    public int Mistakes { get; private set; }

    public TimeSpan TimeLeft(DateTimeOffset now)
    {
        var left = Duration - (now - _started);
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    public bool IsOver(DateTimeOffset now) => TimeLeft(now) == TimeSpan.Zero;

    /// <summary>Answers with a square; true if it was right. Answers after the time is up don't count.</summary>
    public bool Answer(int square, DateTimeOffset now)
    {
        if (IsOver(now)) return false;
        if (square != Target)
        {
            Mistakes++;
            return false;
        }
        Score++;
        Target = Upcoming;
        Upcoming = NextSquare(Target);
        return true;
    }

    /// <summary>Answers with a typed name such as "e4".</summary>
    public bool Answer(string name, DateTimeOffset now) =>
        Squares.TryParse(name.Trim().ToLowerInvariant().AsSpan(), out int square) ? Answer(square, now) : AnswerWrong(now);

    private bool AnswerWrong(DateTimeOffset now)
    {
        if (!IsOver(now)) Mistakes++;
        return false;
    }

    private int NextSquare(int not)
    {
        int square;
        do square = _random.Next(64); while (square == not);
        return square;
    }
}
