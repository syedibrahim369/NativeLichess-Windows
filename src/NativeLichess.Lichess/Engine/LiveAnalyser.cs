using NativeLichess.Chess;

namespace NativeLichess.Lichess.Engine;

/// <summary>How the analysis board searches: lines shown (MultiPV), depth (null: until stopped) and threads.</summary>
public sealed record LiveAnalysisOptions(int Lines = 3, int? Depth = 24, int Threads = 1);

/// <summary>
/// What the engine has found so far for one position. <see cref="Version"/> grows with every update, so a
/// view can tell whether anything changed; <see cref="Finished"/> is true once the search reached its depth.
/// </summary>
public sealed record LiveAnalysis(string Fen, long Version, EngineResult Result, bool Finished, int? TargetDepth)
{
    public EngineLine? Top => Result.Lines.Count > 0 ? Result.Lines[0] : null;

    /// <summary>The depth of the best line, the one the evaluation comes from.</summary>
    public int Depth => Top?.Depth ?? 0;
}

/// <summary>
/// Live engine analysis for a board: one engine process kept alive between positions, one search at a time.
/// <see cref="Analyse"/> stops the current search and starts on the new position; <see cref="Latest"/>
/// always holds the newest result, which a view can poll a few times a second (updates come much faster).
/// Safe to call from the UI thread; the engine runs in the background.
/// </summary>
public sealed class LiveAnalyser : IAsyncDisposable
{
    private readonly string _enginePath;
    private readonly int _hashMb;
    private readonly SemaphoreSlim _starting = new(1, 1);
    private UciEngine? _engine;
    private int _threads;
    private CancellationTokenSource? _search;
    private long _version;
    private volatile LiveAnalysis? _latest;
    private volatile string? _error;
    private bool _disposed;

    public LiveAnalyser(string enginePath, int hashMb = 128)
    {
        _enginePath = enginePath;
        _hashMb = hashMb;
    }

    /// <summary>The newest result of the current search, or null before the first update.</summary>
    public LiveAnalysis? Latest => _latest;

    /// <summary>Why the engine couldn't run, if it couldn't (missing, crashed…).</summary>
    public string? Error => _error;

    /// <summary>The engine's name ("Stockfish 17.1") once it has started.</summary>
    public string? EngineName => _engine?.Name;

    /// <summary>True while a search is running or about to start.</summary>
    public bool IsSearching => _search is { IsCancellationRequested: false };

    /// <summary>Stops the current search and analyses <paramref name="position"/>.</summary>
    public void Analyse(Position position, LiveAnalysisOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Stop();
        var search = new CancellationTokenSource();
        _search = search;
        _error = null;
        _ = RunAsync(position, options, search.Token);
    }

    /// <summary>Stops the current search (the engine stays loaded for the next one).</summary>
    public void Stop()
    {
        _search?.Cancel();
        _search = null;
        _latest = null;
    }

    private async Task RunAsync(Position position, LiveAnalysisOptions options, CancellationToken ct)
    {
        string fen = position.ToFen();
        try
        {
            var engine = await EngineAsync(Math.Max(1, options.Threads), ct).ConfigureAwait(false);
            var result = await engine.StreamAsync(position, options.Depth, options.Lines, update =>
            {
                if (!ct.IsCancellationRequested)
                    _latest = new LiveAnalysis(fen, Interlocked.Increment(ref _version), update, false, options.Depth);
            }, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested && result.Lines.Count > 0)
                _latest = new LiveAnalysis(fen, Interlocked.Increment(ref _version), result, options.Depth is not null, options.Depth);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            if (ct.IsCancellationRequested) return;
            _error = ex.Message;
            await DropEngineAsync().ConfigureAwait(false); // start a fresh one next time
        }
    }

    /// <summary>The running engine, started (or given the new thread count) if needed.</summary>
    private async Task<UciEngine> EngineAsync(int threads, CancellationToken ct)
    {
        await _starting.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_engine is null)
            {
                _engine = await UciEngine.StartAsync(_enginePath, threads, _hashMb, ct).ConfigureAwait(false);
                _threads = threads;
            }
            else if (threads != _threads)
            {
                await _engine.SetThreadsAsync(threads, ct).ConfigureAwait(false);
                _threads = threads;
            }
            return _engine;
        }
        finally
        {
            _starting.Release();
        }
    }

    private async Task DropEngineAsync()
    {
        await _starting.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_engine is not null) await _engine.DisposeAsync().ConfigureAwait(false);
            _engine = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            _engine = null;
        }
        finally
        {
            _starting.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        await DropEngineAsync().ConfigureAwait(false);
        _starting.Dispose();
    }
}
