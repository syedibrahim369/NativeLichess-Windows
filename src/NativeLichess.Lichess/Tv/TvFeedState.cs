using System.Text.Json;
using NativeLichess.Chess;
using NativeLichess.Lichess.Models;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Lichess.Tv;

/// <summary>
/// The state of a Lichess TV channel, built from its feed: the featured game, its position and
/// last move, and both clocks. UI-free so it can be tested; <paramref name="now"/> is in milliseconds.
/// Set <paramref name="chess960"/> for the Chess960 channel (castling is then read as king-takes-rook).
/// </summary>
public sealed class TvFeedState(bool chess960 = false, Func<long>? now = null)
{
    private readonly Func<long> _now = now ?? (() => Environment.TickCount64);

    public string? GameId { get; private set; }
    public ChessColor Orientation { get; private set; } = ChessColor.White;
    public BoardPlayer? White { get; private set; }
    public BoardPlayer? Black { get; private set; }
    public Position Position { get; private set; } = Position.Initial;

    /// <summary>The move that led to <see cref="Position"/>, when it could be worked out.</summary>
    public Move? LastMove { get; private set; }

    /// <summary>True when the last update was a single move played on the previous position (worth animating).</summary>
    public bool LastUpdateWasMove { get; private set; }

    public int? WhiteSeconds { get; private set; }
    public int? BlackSeconds { get; private set; }
    private long _stamp;
    private bool _moved;

    /// <summary>Applies one feed line; returns false when it was not a TV event.</summary>
    public bool HandleLine(string line)
    {
        TvEvent? e;
        try { e = JsonSerializer.Deserialize<TvEvent>(line, LichessClient.Json); }
        catch (JsonException) { return false; }
        if (e?.D is null) return false;
        Handle(e);
        return true;
    }

    public void Handle(TvEvent e)
    {
        var d = e.D!;
        LastUpdateWasMove = false;
        if (e.T == "featured")
        {
            GameId = d.Id;
            Orientation = d.Orientation == "black" ? ChessColor.Black : ChessColor.White;
            var white = d.Players?.FirstOrDefault(p => p.Color == "white");
            var black = d.Players?.FirstOrDefault(p => p.Color == "black");
            White = white?.AsBoardPlayer();
            Black = black?.AsBoardPlayer();
            WhiteSeconds = white?.Seconds;
            BlackSeconds = black?.Seconds;
            LastMove = null;
            _moved = false;
            if (TryParse(d.Fen) is Position start) Position = start;
        }
        else if (e.T == "fen")
        {
            var previous = Position;
            if (TryParse(d.Fen) is Position next)
            {
                Move? move = d.Lm is string lm ? previous.ParseUci(lm) : null;
                bool follows = move is Move m && previous.Play(m).BoardFen() == next.BoardFen();
                LastMove = follows ? move : null;
                LastUpdateWasMove = follows;
                Position = next;
            }
            if (d.Wc is int wc) WhiteSeconds = wc;
            if (d.Bc is int bc) BlackSeconds = bc;
            _moved = true;
        }
        _stamp = _now();
    }

    /// <summary>A clock runs once the game is under way, for the side to move.</summary>
    public bool ClockRunning(ChessColor color) => _moved && Position.SideToMove == color;

    /// <summary>Seconds left for <paramref name="color"/>, counting down the running clock.</summary>
    public double? SecondsLeft(ChessColor color)
    {
        int? secs = color == ChessColor.White ? WhiteSeconds : BlackSeconds;
        if (secs is not int s) return null;
        double elapsed = ClockRunning(color) ? (_now() - _stamp) / 1000.0 : 0;
        return Math.Max(0, s - elapsed);
    }

    public BoardPlayer? Player(ChessColor color) => color == ChessColor.White ? White : Black;

    /// <summary>The feed sends full FENs, but tolerate a board with only some of the fields.</summary>
    private Position? TryParse(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen)) return null;
        try { return Position.FromFen(fen, chess960); }
        catch (FenException) { return null; }
    }
}
