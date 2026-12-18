using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class OfflineGameTests
{
    private static Move Uci(Position p, string uci) => p.LegalMoves.First(m => m.ToUci(p.IsChess960) == uci);

    [Fact]
    public void PlaysAndTakesBack()
    {
        var g = new OfflineGame(Position.Initial, Color.White, 3);
        Assert.True(g.IsPlayersTurn);
        Assert.False(g.CanTakeback);
        Assert.True(g.PlayerMove(Uci(g.Current, "e2e4")));
        Assert.False(g.PlayerMove(Uci(g.Current, "e7e5"))); // Stockfish's turn
        Assert.True(g.IsEnginesTurn);

        // A reply for a position the game has left is ignored.
        Assert.False(g.EngineMove(Position.Initial, "e7e5"));
        Assert.True(g.EngineMove(g.Current, "e7e5"));
        Assert.True(g.IsPlayersTurn);

        // On your turn a takeback removes Stockfish's reply and your move.
        Assert.True(g.Takeback());
        Assert.Equal(0, g.Game.PlyCount);
        Assert.Equal(1, g.Takebacks);

        // While Stockfish is thinking it removes just your move.
        g.PlayerMove(Uci(g.Current, "d2d4"));
        Assert.True(g.Takeback());
        Assert.Equal(0, g.Game.PlyCount);
    }

    [Fact]
    public void TakebackKeepsStockfishsFirstMoveWhenYouPlayBlack()
    {
        var g = new OfflineGame(Position.Initial, Color.Black, 1);
        Assert.True(g.IsEnginesTurn);
        Assert.True(g.EngineMove(g.Current, "e2e4"));
        Assert.False(g.CanTakeback);
        Assert.False(g.Takeback());
        g.PlayerMove(Uci(g.Current, "c7c5"));
        g.EngineMove(g.Current, "g1f3");
        Assert.True(g.Takeback());
        Assert.Equal(1, g.Game.PlyCount);
        Assert.True(g.IsPlayersTurn);
    }

    [Fact]
    public void ResultsAndResigning()
    {
        // Fool's mate against White.
        var g = new OfflineGame(Position.Initial, Color.White, 8);
        g.PlayerMove(Uci(g.Current, "f2f3"));
        g.EngineMove(g.Current, "e7e5");
        g.PlayerMove(Uci(g.Current, "g2g4"));
        g.EngineMove(g.Current, "d8h4");
        Assert.True(g.IsOver);
        Assert.Equal("0-1", g.Score);
        Assert.Equal("Checkmate. Stockfish wins.", g.ResultText);
        Assert.Null(g.Save());

        var r = new OfflineGame(Position.Initial, Color.Black, 2);
        r.Resign();
        Assert.True(r.IsOver);
        Assert.Equal("1-0", r.Score);
        Assert.Equal("You resigned. Stockfish wins.", r.ResultText);
        Assert.Equal("Stockfish level 2 vs You", r.Title);
    }

    [Fact]
    public void SavesAndRestores()
    {
        var g = new OfflineGame(Position.Initial, Color.Black, 5);
        g.EngineMove(g.Current, "d2d4");
        g.PlayerMove(Uci(g.Current, "g8f6"));
        g.CountHint();
        string json = g.Save()!;

        var back = OfflineGame.Restore(json)!;
        Assert.Equal(Color.Black, back.PlayerColor);
        Assert.Equal(5, back.Level);
        Assert.Equal(1, back.HintsUsed);
        Assert.Equal(["d4", "Nf6"], back.Game.SanMoves);
        Assert.True(back.IsEnginesTurn);

        Assert.Null(OfflineGame.Restore(""));
        Assert.Null(OfflineGame.Restore("{not json"));
    }

    [Fact]
    public void Chess960StartPositions()
    {
        Assert.Equal("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR", OfflineGame.Chess960Start(518).ToFen().Split(' ')[0]);
        Assert.Equal("bbqnnrkr", OfflineGame.Chess960Start(0).ToFen().Split('/')[0]);
        Assert.Equal("rkrnnqbb", OfflineGame.Chess960Start(959).ToFen().Split('/')[0]);

        var seen = new HashSet<string>();
        for (int n = 0; n < 960; n++)
        {
            var p = OfflineGame.Chess960Start(n);
            string rank = p.ToFen().Split('/')[0];
            Assert.True(seen.Add(rank), $"#{n} repeats {rank}");
            int k = rank.IndexOf('k'), r1 = rank.IndexOf('r'), r2 = rank.LastIndexOf('r');
            Assert.True(r1 < k && k < r2, $"#{n} {rank}: king not between the rooks");
            Assert.NotEqual(rank.IndexOf('b') % 2, rank.LastIndexOf('b') % 2);
            Assert.True(p.IsChess960);
            // Every pawn can move one or two squares (other first moves vary: a corner knight has one,
            // and with the king on f1 and a rook on g1 castling is legal at once).
            Assert.Equal(16, p.LegalMoves.Count(m => p[m.From].Type == PieceType.Pawn));
        }

        // Castling works from a shuffled start, and a saved 960 game restores.
        var g = new OfflineGame(OfflineGame.Chess960Start(0), Color.White, 1);
        g.PlayerMove(Uci(g.Current, "e2e4"));
        var back = OfflineGame.Restore(g.Save())!;
        Assert.True(back.Game.StartPosition.IsChess960);
        Assert.Equal(1, back.Game.PlyCount);
    }

    [Fact]
    public async Task StockfishPlaysAtAWeakLevel()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "engine", "stockfish.exe"));
        if (!File.Exists(path)) return; // engine not downloaded

        await using var engine = await UciEngine.StartAsync(path);
        var g = new OfflineGame(Position.Initial, Color.Black, 1);
        for (int i = 0; i < 3 && !g.IsOver; i++)
        {
            var searched = g.Current;
            string? uci = await engine.BestMoveAsync(searched, g.Strength.Skill, g.Strength.Depth, g.Strength.MovetimeMs);
            Assert.True(g.EngineMove(searched, uci), $"Stockfish played {uci}");
            g.PlayerMove(g.Current.LegalMoves[0]);
        }
        Assert.Equal(6, g.Game.PlyCount);

        // Full strength still finds mate in one.
        var mate = Position.FromFen("6k1/5ppp/8/8/8/8/8/R5K1 w - - 0 1");
        Assert.Equal("a1a8", await engine.BestMoveAsync(mate, 20, 10, 500));
    }
}
