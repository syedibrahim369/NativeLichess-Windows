using NativeLichess.Chess;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess.Puzzles;

public enum RunMode
{
    /// <summary>Solve as many as possible before the clock runs out; three mistakes end the run.</summary>
    Timed,

    /// <summary>No clock; puzzles get harder; one mistake ends the run, with one skip allowed.</summary>
    Streak,
}

public enum RunPhase
{
    Ready,
    Running,
    Finished,
}

public enum RunMoveResult
{
    Ignored,
    /// <summary>Right so far; the reply is due (call <see cref="PuzzleRun.PlayReply"/>).</summary>
    Correct,
    /// <summary>Puzzle solved; move on with <see cref="PuzzleRun.NextPuzzle"/>.</summary>
    Solved,
    /// <summary>A strike in a timed run; move on with <see cref="PuzzleRun.NextPuzzle"/>.</summary>
    Wrong,
    /// <summary>That mistake ended the run.</summary>
    RunOver,
}

public sealed record RunResult(PuzzleResponse Puzzle, bool Solved);

/// <summary>
/// A run of puzzles against the clock or as a streak, without any UI or network: the page feeds it
/// puzzles (<see cref="Add"/>) and moves, and adds the pauses. Nothing is sent to Lichess.
/// </summary>
public sealed class PuzzleRun(RunMode mode, int durationSeconds = 180, Func<long>? now = null)
{
    public const int MaxStrikes = 3;
    public static readonly IReadOnlyList<int> Durations = [180, 300];
    public static readonly IReadOnlyList<string> StreakTiers = ["easiest", "easier", "normal", "harder", "hardest"];

    private readonly Func<long> _now = now ?? (() => Environment.TickCount64);
    private readonly List<PuzzleResponse> _queue = [];
    private readonly HashSet<string> _known = [];
    private long _endsAt;

    public RunMode Mode { get; } = mode;
    public int DurationSeconds { get; } = durationSeconds;
    public RunPhase Phase { get; private set; } = RunPhase.Ready;
    public int Score { get; private set; }
    public int Strikes { get; private set; }
    public bool SkipUsed { get; private set; }

    /// <summary>Streak: index into <see cref="StreakTiers"/> of the puzzles being fetched.</summary>
    public int Tier { get; private set; }

    public List<RunResult> Results { get; } = [];
    public PuzzleSession? Current { get; private set; }
    public int Queued => _queue.Count;

    /// <summary>The difficulty to fetch more puzzles at.</summary>
    public string Difficulty => Mode == RunMode.Streak ? StreakTiers[Tier] : "easier";

    /// <summary>Time to fetch more: the page should <see cref="Add"/> another batch.</summary>
    public bool NeedsMore => Phase != RunPhase.Finished && _queue.Count < (Mode == RunMode.Streak ? 4 : 3);

    /// <summary>
    /// Adds puzzles, skipping ones already seen in this run. Timed runs keep the queue easiest first;
    /// a streak adds each new (harder) batch after the current one. Returns how many were added.
    /// </summary>
    public int Add(IEnumerable<PuzzleResponse> puzzles)
    {
        var fresh = puzzles.Where(p => _known.Add(p.Puzzle.Id)).OrderBy(p => p.Puzzle.Rating).ToList();
        _queue.AddRange(fresh);
        if (Mode == RunMode.Timed && Phase == RunPhase.Ready) _queue.Sort((a, b) => a.Puzzle.Rating.CompareTo(b.Puzzle.Rating));
        return fresh.Count;
    }

    /// <summary>Streak: move on to harder puzzles for the next fetch.</summary>
    public void NextTier()
    {
        if (Tier < StreakTiers.Count - 1) Tier++;
    }

    public void Start()
    {
        if (Phase != RunPhase.Ready) return;
        Phase = RunPhase.Running;
        _endsAt = _now() + DurationSeconds * 1000L;
        NextPuzzle();
    }

    /// <summary>Shows the next queued puzzle; <see cref="Current"/> is null while the queue is empty.</summary>
    public void NextPuzzle()
    {
        Current = null;
        if (Phase != RunPhase.Running) return;
        while (_queue.Count > 0)
        {
            var next = _queue[0];
            _queue.RemoveAt(0);
            try
            {
                Current = PuzzleSession.Create(next);
                return;
            }
            catch (FormatException)
            {
                // A puzzle that doesn't parse is just left out.
            }
        }
    }

    public double SecondsLeft => Mode == RunMode.Timed && Phase == RunPhase.Running
        ? Math.Max(0, (_endsAt - _now()) / 1000.0)
        : Mode == RunMode.Timed && Phase == RunPhase.Ready ? DurationSeconds : 0;

    /// <summary>Ends a timed run once the clock reaches zero. Returns true if it just ended.</summary>
    public bool CheckTime()
    {
        if (Mode != RunMode.Timed || Phase != RunPhase.Running || _now() < _endsAt) return false;
        Finish();
        return true;
    }

    public RunMoveResult Move(Move move)
    {
        if (Phase != RunPhase.Running || Current is not PuzzleSession s || !s.IsPlayersTurn) return RunMoveResult.Ignored;
        switch (s.TryMove(move))
        {
            case PuzzleMoveResult.Correct:
                return RunMoveResult.Correct;
            case PuzzleMoveResult.Solved:
                Score++;
                Results.Add(new RunResult(s.Data, true));
                return RunMoveResult.Solved;
            case PuzzleMoveResult.Wrong:
                Results.Add(new RunResult(s.Data, false));
                if (Mode == RunMode.Streak || ++Strikes >= MaxStrikes)
                {
                    Finish();
                    return RunMoveResult.RunOver;
                }
                return RunMoveResult.Wrong;
            default:
                return RunMoveResult.Ignored;
        }
    }

    /// <summary>Plays the reply after a correct move. A reply that completes the puzzle counts it as solved.</summary>
    public Move? PlayReply()
    {
        if (Phase != RunPhase.Running || Current is not PuzzleSession s) return null;
        var reply = s.PlayReply();
        if (reply is not null && s.Feedback == PuzzleFeedback.Solved)
        {
            Score++;
            Results.Add(new RunResult(s.Data, true));
        }
        return reply;
    }

    /// <summary>Streak: skips the current puzzle, once per run.</summary>
    public bool Skip()
    {
        if (Mode != RunMode.Streak || SkipUsed || Phase != RunPhase.Running) return false;
        SkipUsed = true;
        NextPuzzle();
        return true;
    }

    public void Finish()
    {
        if (Phase == RunPhase.Finished) return;
        Phase = RunPhase.Finished;
        Current = null;
    }

    /// <summary>The highest-rated puzzle solved, if any.</summary>
    public int? HighestSolved => Results.Where(r => r.Solved).Select(r => (int?)r.Puzzle.Puzzle.Rating).Max();
}
