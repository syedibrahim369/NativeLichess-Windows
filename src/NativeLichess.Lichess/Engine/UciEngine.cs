using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;
using NativeLichess.Chess;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess.Engine;

/// <summary>An engine score from White's point of view: centipawns, or mate in N (negative: Black mates).</summary>
public readonly record struct EngineScore(int? Cp, int? Mate)
{
    public static EngineScore Centipawns(int cp) => new(cp, null);

    public static EngineScore MateIn(int moves) => new(null, moves);

    /// <summary>White's winning chances in percent (0–100), on Lichess's curve.</summary>
    public double WhiteWin => 100 * EvalMath.WhiteShare(Cp, Mate);

    /// <summary>Winning chances in percent for one side.</summary>
    public double WinFor(Color color) => color == Color.White ? WhiteWin : 100 - WhiteWin;

    /// <summary>"+0.3", "#-2" …</summary>
    public string Label => EvalMath.Label(Cp, Mate);

    /// <summary>A score the engine gave from the side to move's point of view.</summary>
    public static EngineScore FromSideToMove(int? cp, int? mate, Color sideToMove) =>
        sideToMove == Color.White ? new(cp, mate) : new(-cp, -mate);
}

/// <summary>One line of a search: its rank (1 is best), depth, score and moves in UCI.</summary>
public sealed record EngineLine(int Rank, int Depth, EngineScore Score, IReadOnlyList<string> Pv);

public sealed record EngineResult(string? BestMove, IReadOnlyList<EngineLine> Lines);

/// <summary>
/// Stockfish (or any UCI engine) running as a child process. One search at a time; cancelling a search
/// stops it. Dispose to quit the engine.
/// </summary>
public sealed class UciEngine : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new() { SingleReader = true });
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _multiPv = 1;
    private bool _chess960;
    private int _skill = 20;

    private UciEngine(Process process)
    {
        _process = process;
        _ = Task.Run(ReadLoopAsync);
    }

    public string Name { get; private set; } = "Engine";

    /// <summary>Where the app keeps Stockfish: an Engine folder next to the app.</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Engine", "stockfish.exe");

    /// <summary>Starts the engine and waits until it is ready.</summary>
    public static async Task<UciEngine> StartAsync(string path, int threads = 1, int hashMb = 64, CancellationToken ct = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Stockfish wasn't found.", path);
        var info = new ProcessStartInfo(path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path)!,
        };
        var process = Process.Start(info) ?? throw new InvalidOperationException("Stockfish didn't start.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal; // keep the app responsive
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }

        var engine = new UciEngine(process);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            engine.Send("uci");
            await foreach (string line in engine.ReadUntilAsync("uciok", timeout.Token))
                if (line.StartsWith("id name ", StringComparison.Ordinal)) engine.Name = line[8..];
            engine.Send($"setoption name Threads value {Math.Max(1, threads)}");
            engine.Send($"setoption name Hash value {Math.Max(1, hashMb)}");
            await engine.ReadyAsync(timeout.Token);
            return engine;
        }
        catch
        {
            await engine.DisposeAsync();
            throw;
        }
    }

    /// <summary>Tells the engine a new game starts (clears its hash table).</summary>
    public async Task NewGameAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Send("ucinewgame");
            await ReadyAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Searches a position for a fixed time and returns the best move and the top <paramref name="multiPv"/>
    /// lines, with scores from White's point of view.
    /// </summary>
    public Task<EngineResult> AnalyseAsync(Position position, int movetimeMs, int multiPv = 1, CancellationToken ct = default) =>
        SearchAsync(position, $"movetime {Math.Max(10, movetimeMs)}", multiPv, 20, ct);

    /// <summary>Searches a position to a fixed depth: the same answer however busy the computer is.</summary>
    public Task<EngineResult> AnalyseToDepthAsync(Position position, int depth, int multiPv = 1, CancellationToken ct = default) =>
        SearchAsync(position, $"depth {Math.Max(1, depth)}", multiPv, 20, ct);

    /// <summary>
    /// The move Stockfish plays at a given strength: its Skill Level (0–20) with a depth and time limit.
    /// Null when there is no legal move.
    /// </summary>
    public async Task<string?> BestMoveAsync(Position position, int skill, int depth, int movetimeMs, CancellationToken ct = default) =>
        (await SearchAsync(position, $"depth {Math.Max(1, depth)} movetime {Math.Max(10, movetimeMs)}", 1, skill, ct).ConfigureAwait(false)).BestMove;

    /// <summary>
    /// Streams a search: <paramref name="onUpdate"/> gets the current lines (best first) each time the engine
    /// reports one. Searches to <paramref name="depth"/>, or until cancelled when it is null ("go infinite").
    /// Cancelling sends "stop" and waits for "bestmove", so the next search starts clean; it returns what was
    /// found instead of throwing. One search runs at a time: a new one waits for the previous one to stop.
    /// </summary>
    public async Task<EngineResult> StreamAsync(Position position, int? depth, int multiPv, Action<EngineResult> onUpdate, CancellationToken ct = default)
    {
        string go = depth is int d ? $"depth {Math.Max(1, d)}" : "infinite";
        try
        {
            return await SearchAsync(position, go, Math.Clamp(multiPv, 1, 500), 20, ct, onUpdate).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new EngineResult(null, []); // cancelled before it started
        }
    }

    /// <summary>Sets the number of search threads (between searches).</summary>
    public async Task SetThreadsAsync(int threads, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Send($"setoption name Threads value {Math.Max(1, threads)}");
            await ReadyAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<EngineResult> SearchAsync(Position position, string go, int multiPv, int skill, CancellationToken ct,
        Action<EngineResult>? onUpdate = null)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            skill = Math.Clamp(skill, 0, 20);
            if (skill != _skill)
            {
                Send($"setoption name Skill Level value {skill}");
                _skill = skill;
            }
            if (multiPv != _multiPv)
            {
                Send($"setoption name MultiPV value {multiPv}");
                _multiPv = multiPv;
            }
            if (position.IsChess960 != _chess960)
            {
                Send($"setoption name UCI_Chess960 value {(position.IsChess960 ? "true" : "false")}");
                _chess960 = position.IsChess960;
            }
            Send("position fen " + position.ToFen());
            Send("go " + go);

            var lines = new SortedDictionary<int, EngineLine>();
            string? best = null;
            bool stopped = false;
            using var stopOnCancel = ct.Register(() =>
            {
                stopped = true;
                Send("stop");
            });
            // The search always ends with "bestmove", also after "stop".
            await foreach (string line in ReadUntilAsync("bestmove", CancellationToken.None).ConfigureAwait(false))
            {
                if (line.StartsWith("bestmove", StringComparison.Ordinal))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    best = parts.Length > 1 && parts[1] != "(none)" ? parts[1] : null;
                }
                else if (ParseInfo(line, position.SideToMove) is EngineLine info && info.Rank <= multiPv)
                {
                    lines[info.Rank] = info;
                    if (onUpdate is not null && !stopped)
                        onUpdate(new EngineResult(lines.TryGetValue(1, out var top) ? top.Pv[0] : null, lines.Values.ToList()));
                }
            }
            if (onUpdate is null && (stopped || ct.IsCancellationRequested)) throw new OperationCanceledException(ct);
            return new EngineResult(best ?? (lines.TryGetValue(1, out var first) ? first.Pv[0] : null), lines.Values.ToList());
        }
        finally
        {
            _gate.Release();
        }
    }
    /// <summary>Parses an "info … score … pv …" line; null for other info lines.</summary>
    public static EngineLine? ParseInfo(string line, Color sideToMove)
    {
        if (!line.StartsWith("info ", StringComparison.Ordinal) || !line.Contains(" pv ", StringComparison.Ordinal)) return null;
        var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int rank = 1, depth = 0;
        int? cp = null, mate = null;
        var pv = new List<string>();
        for (int i = 1; i < t.Length; i++)
        {
            switch (t[i])
            {
                case "multipv" when i + 1 < t.Length:
                    rank = int.Parse(t[++i], CultureInfo.InvariantCulture);
                    break;
                case "depth" when i + 1 < t.Length:
                    depth = int.Parse(t[++i], CultureInfo.InvariantCulture);
                    break;
                case "score" when i + 2 < t.Length:
                    int value = int.Parse(t[i + 2], CultureInfo.InvariantCulture);
                    if (t[i + 1] == "cp") cp = value;
                    else if (t[i + 1] == "mate") mate = value;
                    i += 2;
                    break;
                case "pv":
                    pv.AddRange(t[(i + 1)..]);
                    i = t.Length;
                    break;
            }
        }
        if (cp is null && mate is null || pv.Count == 0) return null;
        // "mate 0" means the side to move is mated (only sent for finished positions).
        if (mate == 0) mate = -1;
        return new EngineLine(rank, depth, EngineScore.FromSideToMove(cp, mate, sideToMove), pv);
    }

    private async Task ReadyAsync(CancellationToken ct)
    {
        Send("isready");
        await foreach (string _ in ReadUntilAsync("readyok", ct).ConfigureAwait(false)) { }
    }

    /// <summary>Yields engine output up to and including the first line starting with <paramref name="end"/>.</summary>
    private async IAsyncEnumerable<string> ReadUntilAsync(string end, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            string line;
            try
            {
                line = await _lines.Reader.ReadAsync(ct).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                throw new InvalidOperationException("Stockfish stopped unexpectedly.");
            }
            yield return line;
            if (line.StartsWith(end, StringComparison.Ordinal)) yield break;
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
                _lines.Writer.TryWrite(line.Trim());
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
        _lines.Writer.TryComplete();
    }

    private void Send(string command)
    {
        try
        {
            _process.StandardInput.WriteLine(command);
            _process.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        Send("quit");
        try
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { _process.Kill(); } catch (InvalidOperationException) { }
        }
        _process.Dispose();
        _gate.Dispose();
    }
}
