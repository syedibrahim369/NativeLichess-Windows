using System.Text.Json;
using NativeLichess.Chess;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Lichess.Play;

/// <summary>What a game-stream line changed, so the UI can update only what it needs.</summary>
public enum LiveGameChange
{
    None,
    Full,
    State,
    Chat,
    OpponentGone,
}

/// <summary>
/// The state of one live game, built from the Board API game stream. Has no UI: the game page
/// feeds it stream lines and reads it back. Times are in milliseconds from <c>now</c>.
/// </summary>
public sealed class LiveGameState(string gameId, Func<long>? now = null)
{
    private readonly Func<long> _now = now ?? (() => Environment.TickCount64);
    private List<string> _serverMoves = [];
    private long _stamp;

    public string GameId { get; } = gameId;

    public BoardPlayer? White { get; private set; }

    public BoardPlayer? Black { get; private set; }

    public Color MyColor { get; private set; } = Color.White;

    /// <summary>False when watching someone else's game.</summary>
    public bool IsPlayer { get; private set; }

    public bool HasLoaded { get; private set; }

    public string? Speed { get; private set; }

    public bool Rated { get; private set; }

    public bool IsChess960 { get; private set; }

    public Game Game { get; private set; } = new();

    public string Status { get; private set; } = "created";

    public string? Winner { get; private set; }

    public bool HasClock { get; private set; }

    public long? WhiteMs { get; private set; }

    public long? BlackMs { get; private set; }

    public Color? DrawOffer { get; private set; }

    public Color? TakebackOffer { get; private set; }

    public bool OpponentGone { get; private set; }

    /// <summary>Seconds until the player may claim victory after the opponent left (0 = now).</summary>
    public int? ClaimWinInSeconds { get; private set; }

    public List<(string User, string Text)> Chat { get; } = [];

    public bool IsOver => Status is not ("created" or "started");

    public Position LivePosition => Game.Current;

    public bool IsMyTurn => IsPlayer && !IsOver && LivePosition.SideToMove == MyColor;

    /// <summary>Lichess starts the clocks after each side's first move.</summary>
    public bool ClockRunning => Status == "started" && Game.PlyCount >= 2;

    public BoardPlayer? Me => MyColor == Color.White ? White : Black;

    public BoardPlayer? Opponent => MyColor == Color.White ? Black : White;

    public bool AgainstAi => White?.AiLevel is not null || Black?.AiLevel is not null;

    /// <summary>A real-time game against a person: engine help stays off while one is running.</summary>
    public bool IsLiveAgainstHuman => IsPlayer && !AgainstAi && Speed != "correspondence" && !IsOver;

    public string Title => $"{White?.DisplayName ?? "White"} vs {Black?.DisplayName ?? "Black"}";

    public string? ResultText
    {
        get
        {
            if (!IsOver) return null;
            string? w = Winner switch { "white" => "White", "black" => "Black", _ => null };
            return Status switch
            {
                "mate" => $"Checkmate · {w} is victorious",
                "resign" => $"{(Winner == "white" ? "Black" : "White")} resigned · {w} is victorious",
                "outoftime" or "timeout" => w is null ? "Time out · Draw" : $"Time out · {w} is victorious",
                "stalemate" => "Stalemate · Draw",
                "draw" => "Draw",
                "aborted" => "Game aborted",
                "noStart" => "The game didn't start",
                "cheat" => "Cheat detected",
                "variantEnd" => w is null ? "Variant ending · Draw" : $"Variant ending · {w} is victorious",
                _ => w is null ? Capitalize(Status) : $"{w} is victorious",
            };
        }
    }

    /// <summary>"1-0", "0-1", "½-½" or "*".</summary>
    public string Score => !IsOver ? "*" : Winner switch { "white" => "1-0", "black" => "0-1", _ => Status == "aborted" ? "*" : "½-½" };

    // ------------------------------------------------------------------ stream input

    /// <summary>Applies one line of the game stream.</summary>
    public LiveGameChange HandleLine(string json, string? myId)
    {
        BoardEvent? e;
        try
        {
            e = JsonSerializer.Deserialize<BoardEvent>(json, LichessClient.Json);
        }
        catch (JsonException)
        {
            return LiveGameChange.None;
        }
        return e is null ? LiveGameChange.None : Handle(e, myId);
    }

    public LiveGameChange Handle(BoardEvent e, string? myId)
    {
        switch (e.Type)
        {
            case "gameFull":
                White = e.White;
                Black = e.Black;
                Speed = e.Speed;
                Rated = e.Rated ?? false;
                HasClock = e.Clock is not null;
                IsChess960 = e.Variant?.Key == "chess960";
                string? me = myId?.ToLowerInvariant();
                if (me is not null && e.Black?.Id?.ToLowerInvariant() == me) (MyColor, IsPlayer) = (Color.Black, true);
                else if (me is not null && e.White?.Id?.ToLowerInvariant() == me) (MyColor, IsPlayer) = (Color.White, true);
                else (MyColor, IsPlayer) = (Color.White, false);

                var start = Position.Initial;
                if (e.InitialFen is { } fen && fen != "startpos" && Position.TryFromFen(fen, out var p, IsChess960)) start = p!;
                else if (IsChess960) start = Position.FromFen(start.ToFen(), chess960: true);
                if (Game.StartPosition.ToFen() != start.ToFen() || Game.StartPosition.IsChess960 != start.IsChess960)
                {
                    Game = new Game(start);
                    _serverMoves = [];
                }
                if (e.State is { } state) ApplyState(state);
                HasLoaded = true;
                return LiveGameChange.Full;

            case "gameState":
                if (e.AsState is not { } s) return LiveGameChange.None;
                ApplyState(s);
                return LiveGameChange.State;

            case "chatLine":
                if (e.Username is null || e.Text is null) return LiveGameChange.None;
                Chat.Add((e.Username, e.Text));
                return LiveGameChange.Chat;

            case "opponentGone":
                OpponentGone = e.Gone ?? false;
                ClaimWinInSeconds = OpponentGone ? e.ClaimWinInSeconds : null;
                return LiveGameChange.OpponentGone;

            default:
                return LiveGameChange.None;
        }
    }

    /// <summary>Brings the game up to the server's moves, clocks, status and offers. Returns the moves that were added.</summary>
    public List<Move> ApplyState(BoardState state)
    {
        var added = new List<Move>();
        var ucis = state.Moves.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        _serverMoves = ucis;

        if (SharesPrefix(ucis))
        {
            for (int i = Game.PlyCount; i < ucis.Count; i++)
            {
                if (Game.Current.ParseUci(ucis[i]) is not Move move) break;
                Game.Play(move);
                added.Add(move);
            }
        }
        else
        {
            RebuildFromServer();
        }

        WhiteMs = state.Wtime;
        BlackMs = state.Btime;
        _stamp = _now();
        if (state.Status is { } status) Status = status;
        Winner = state.Winner;
        DrawOffer = state.Wdraw == true ? Color.White : state.Bdraw == true ? Color.Black : null;
        TakebackOffer = state.Wtakeback == true ? Color.White : state.Btakeback == true ? Color.Black : null;
        if (IsOver) OpponentGone = false;
        return added;
    }

    /// <summary>True when the local moves are the start of the server's moves (so only new ones need playing).</summary>
    private bool SharesPrefix(List<string> ucis)
    {
        if (ucis.Count < Game.PlyCount) return false;
        for (int i = 0; i < Game.PlyCount; i++)
            if (Game.Positions[i].ParseUci(ucis[i]) != Game.Moves[i]) return false;
        return true;
    }

    private void RebuildFromServer()
    {
        var game = new Game(Game.StartPosition);
        foreach (string uci in _serverMoves)
            if (!game.TryPlayUci(uci)) break;
        Game = game;
    }

    // ------------------------------------------------------------------ local moves

    /// <summary>
    /// Plays the user's move straight away (the next gameState confirms it) and takes the time it
    /// took off the user's clock, so the clock doesn't jump back.
    /// </summary>
    public bool PlayLocal(Move move)
    {
        if (!IsMyTurn || !Game.Current.IsLegal(move)) return false;
        if (ClockRunning)
        {
            long elapsed = _now() - _stamp;
            if (MyColor == Color.White && WhiteMs is long w) WhiteMs = Math.Max(0, w - elapsed);
            if (MyColor == Color.Black && BlackMs is long b) BlackMs = Math.Max(0, b - elapsed);
        }
        Game.Play(move);
        _stamp = _now();
        return true;
    }

    /// <summary>Undoes optimistic moves when Lichess rejects one.</summary>
    public void RevertToServer() => RebuildFromServer();

    /// <summary>Time left on a clock, counting down for the side to move.</summary>
    public double? SecondsLeft(Color color)
    {
        if (!HasClock || (color == Color.White ? WhiteMs : BlackMs) is not long ms) return null;
        double seconds = ms / 1000.0;
        if (ClockRunning && LivePosition.SideToMove == color) seconds -= (_now() - _stamp) / 1000.0;
        return Math.Max(0, seconds);
    }

    /// <summary>"4:59", "0:09.4", "1:02:03".</summary>
    public static string FormatClock(double seconds)
    {
        if (seconds < 10)
        {
            int tenths = (int)Math.Floor(seconds * 10);
            return $"0:{tenths / 10:00}.{tenths % 10}";
        }
        int total = (int)Math.Floor(seconds);
        return total >= 3600 ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60}:{total % 60:00}";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
