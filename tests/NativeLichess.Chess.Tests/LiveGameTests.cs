using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.Play;

namespace NativeLichess.Chess.Tests;

public class LiveGameTests
{
    private long _now = 1_000_000;

    private LiveGameState NewGame() => new("abcd1234", () => _now);

    private const string GameFull = """
        {"type":"gameFull","id":"abcd1234","rated":true,"speed":"rapid","variant":{"key":"standard","name":"Standard"},
         "clock":{"initial":600000,"increment":5000},
         "white":{"id":"alice","name":"Alice","rating":1500},
         "black":{"id":"bob","name":"Bob","title":"FM","rating":2300},
         "initialFen":"startpos",
         "state":{"type":"gameState","moves":"e2e4 e7e5","wtime":598000,"btime":600000,"winc":5000,"binc":5000,"status":"started"}}
        """;

    [Fact]
    public void GameFullSetsPlayersColorMovesAndClocks()
    {
        var game = NewGame();
        Assert.Equal(LiveGameChange.Full, game.HandleLine(GameFull, "Bob"));
        Assert.True(game.IsPlayer);
        Assert.Equal(Color.Black, game.MyColor);
        Assert.Equal("Alice", game.Opponent?.DisplayName);
        Assert.Equal(2, game.Game.PlyCount);
        Assert.False(game.IsMyTurn);
        Assert.True(game.ClockRunning);
        Assert.True(game.IsLiveAgainstHuman);

        _now += 1500; // white thinks for 1.5 s
        Assert.Equal(596.5, game.SecondsLeft(Color.White)!.Value, 3);
        Assert.Equal(600, game.SecondsLeft(Color.Black)!.Value, 3);

        var spectator = NewGame();
        spectator.HandleLine(GameFull, "carol");
        Assert.False(spectator.IsPlayer);
    }

    [Fact]
    public void StatesAddMovesAndTakebacksRebuild()
    {
        var game = NewGame();
        game.HandleLine(GameFull, "alice");
        Assert.True(game.IsMyTurn);

        Assert.True(game.PlayLocal(game.LivePosition.ParseUci("g1f3")!.Value));
        Assert.False(game.IsMyTurn);
        game.HandleLine("""{"type":"gameState","moves":"e2e4 e7e5 g1f3 b8c6","wtime":590000,"btime":600000,"status":"started","bdraw":true}""", "alice");
        Assert.Equal(4, game.Game.PlyCount);
        Assert.Equal(Color.Black, game.DrawOffer);

        // A takeback removes the last two moves.
        game.HandleLine("""{"type":"gameState","moves":"e2e4 e7e5","wtime":590000,"btime":600000,"status":"started"}""", "alice");
        Assert.Equal(2, game.Game.PlyCount);
        Assert.Null(game.DrawOffer);

        // A move Lichess rejected is undone.
        game.PlayLocal(game.LivePosition.ParseUci("d2d4")!.Value);
        game.RevertToServer();
        Assert.Equal(2, game.Game.PlyCount);
    }

    [Fact]
    public void ResultsChatAndOpponentGone()
    {
        var game = NewGame();
        game.HandleLine(GameFull, "alice");
        Assert.Equal(LiveGameChange.Chat, game.HandleLine("""{"type":"chatLine","room":"player","username":"Bob","text":"good luck"}""", "alice"));
        Assert.Equal(("Bob", "good luck"), game.Chat[0]);

        game.HandleLine("""{"type":"opponentGone","gone":true,"claimWinInSeconds":0}""", "alice");
        Assert.True(game.OpponentGone);
        Assert.Equal(0, game.ClaimWinInSeconds);

        game.HandleLine("""{"type":"gameState","moves":"e2e4 e7e5","status":"resign","winner":"white"}""", "alice");
        Assert.True(game.IsOver);
        Assert.False(game.OpponentGone);
        Assert.Equal("Black resigned · White is victorious", game.ResultText);
        Assert.Equal("1-0", game.Score);
        Assert.False(game.IsLiveAgainstHuman);
    }

    [Fact]
    public void AiGamesAndChess960StartPositions()
    {
        var game = NewGame();
        game.HandleLine("""
            {"type":"gameFull","id":"x","speed":"rapid","variant":{"key":"chess960"},
             "white":{"id":"me","name":"Me"},"black":{"aiLevel":3},
             "initialFen":"bnrbkrqn/pppppppp/8/8/8/8/PPPPPPPP/BNRBKRQN w KQkq - 0 1",
             "state":{"moves":"","status":"started"}}
            """, "me");
        Assert.True(game.AgainstAi);
        Assert.False(game.IsLiveAgainstHuman);
        Assert.Equal("Stockfish level 3", game.Opponent?.DisplayName);
        Assert.True(game.LivePosition.IsChess960);
        Assert.False(game.HasClock);
        Assert.Null(game.SecondsLeft(Color.White));
    }

    [Theory]
    [InlineData(299.99, "4:59")]
    [InlineData(9.46, "0:09.4")]
    [InlineData(0, "0:00.0")]
    [InlineData(3723, "1:02:03")]
    public void ClockFormat(double seconds, string expected) => Assert.Equal(expected, LiveGameState.FormatClock(seconds));

    [Fact]
    public void ChallengeLabels()
    {
        Assert.Equal("10+5", ChallengeClock.Minutes(10, 5).Label);
        Assert.Equal("3 days", ChallengeClock.Correspondence(3).Label);
        Assert.Equal("Unlimited", ChallengeClock.Unlimited.Label);

        var challenge = new Challenge("c1", "created", null, null, new VariantInfo("chess960", "Chess960", null), true, "rapid",
            new ChallengeTimeControl("clock", 600, 5, "10+5", null), "random", null);
        Assert.Equal("10+5 · Rated · Chess960", challenge.Summary);
    }
}
