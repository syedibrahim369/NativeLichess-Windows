using NativeLichess.Chess;

namespace NativeLichess.Chess.Tests;

public class NotationTests
{
    [Fact]
    public void FenRoundTrips()
    {
        string[] fens =
        [
            Position.StartFen,
            "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1",
            "rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8",
            "8/8/8/8/8/8/8/K6k b - - 50 80",
        ];
        foreach (string fen in fens) Assert.Equal(fen, Position.FromFen(fen).ToFen());
    }

    [Fact]
    public void EnPassantSquareOnlyWrittenWhenCaptureIsLegal()
    {
        var game = new Game();
        game.TryPlaySan("e4");
        // No black pawn can capture on e3, so the FEN omits it (as Lichess does).
        Assert.Equal("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1", game.Current.ToFen());

        foreach (string san in new[] { "d5", "e5", "f5" }) Assert.True(game.TryPlaySan(san));
        Assert.EndsWith("w KQkq f6 0 3", game.Current.ToFen());
        Assert.True(game.TryPlaySan("exf6"));
        Assert.Equal("exf6", game.SanMoves[^1]);
    }

    [Fact]
    public void InvalidFenThrows()
    {
        Assert.Throws<FenException>(() => Position.FromFen("8/8/8/8/8/8/8/8 w - - 0 1"));
        Assert.Throws<FenException>(() => Position.FromFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP w KQkq - 0 1"));
        Assert.False(Position.TryFromFen("not a fen", out _));
    }

    [Fact]
    public void SanDisambiguation()
    {
        // Knights on b1 and f1 can both reach d2; rooks on a1 and a7 can both reach a4.
        var p = Position.FromFen("4k3/R7/8/8/8/8/8/RN2KN2 w - - 0 1");
        Assert.Equal("Nbd2", p.ToSan(p.ParseUci("b1d2")!.Value));
        Assert.Equal("Nfd2", p.ToSan(p.ParseUci("f1d2")!.Value));
        Assert.Equal("R1a4", p.ToSan(p.ParseUci("a1a4")!.Value));
        Assert.Equal("R7a4", p.ToSan(p.ParseUci("a7a4")!.Value));
        Assert.Null(p.ParseSan("Nd2")); // ambiguous
        Assert.Equal(p.ParseUci("b1d2"), p.ParseSan("Nbd2"));
        Assert.Equal(p.ParseUci("b1d2"), p.ParseSan("Nb1d2"));
    }

    [Fact]
    public void CheckAndMateSuffixes()
    {
        var game = new Game();
        foreach (string san in new[] { "f3", "e5", "g4" }) Assert.True(game.TryPlaySan(san));
        var mate = game.Current.ParseSan("Qh4")!.Value;
        Assert.Equal("Qh4#", game.Current.ToSan(mate));
        game.Play(mate);
        Assert.Equal(GameStatus.Checkmate, game.Status);
        Assert.Equal("0-1", game.RulesResult);
    }

    [Fact]
    public void PromotionNotation()
    {
        var p = Position.FromFen("7k/P7/8/8/8/8/8/K7 w - - 0 1");
        var move = p.ParseUci("a7a8q")!.Value;
        Assert.Equal(PieceType.Queen, move.Promotion);
        Assert.Equal("a8=Q+", p.ToSan(move));
        Assert.Equal(move, p.ParseSan("a8=Q"));
        Assert.Equal(move, p.ParseSan("a8Q"));
        Assert.Equal(p.ParseUci("a7a8n"), p.ParseSan("a8=N"));
        Assert.Null(p.ParseUci("a7a8"));
        Assert.Equal(4, p.MovesBetween(Squares.Parse("a7"), Squares.Parse("a8")).Count);
    }

    [Fact]
    public void CastlingUciForms()
    {
        var p = Position.FromFen("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");
        var kingside = p.ParseUci("e1g1")!.Value;
        Assert.Equal(MoveKind.CastleKingside, kingside.Kind);
        Assert.Equal(kingside, p.ParseUci("e1h1"));
        Assert.Equal("e1g1", kingside.ToUci());
        Assert.Equal("e1h1", kingside.ToUci(chess960: true));
        Assert.Equal("O-O-O", p.ToSan(p.ParseUci("e1c1")!.Value));
        Assert.Equal(kingside, p.ParseSan("0-0"));

        var after = p.Play(kingside);
        Assert.Equal("r3k2r/8/8/8/8/8/8/R4RK1 b kq - 1 1", after.ToFen());
    }

    [Fact]
    public void CannotCastleThroughCheck()
    {
        // The black rook on f8 covers f1.
        var p = Position.FromFen("4kr2/8/8/8/8/8/8/R3K2R w KQ - 0 1");
        Assert.Null(p.ParseUci("e1g1"));
        Assert.NotNull(p.ParseUci("e1c1"));
    }

    [Fact]
    public void Chess960CastlingWithKingOnItsDestination()
    {
        // King already on g1 with the rook on h1: castling moves only the rook.
        var p = Position.FromFen("6kr/8/8/8/8/8/8/6KR w Hh - 0 1", chess960: true);
        var castle = p.ParseUci("g1h1")!.Value;
        Assert.True(castle.IsCastle);
        Assert.Equal("O-O", p.ToSan(castle));
        Assert.Equal("6kr/8/8/8/8/8/8/5RK1 b k - 1 1", p.Play(castle).ToFen());
    }

    [Fact]
    public void DrawDetection()
    {
        Assert.True(Position.FromFen("8/8/8/4k3/8/8/8/4K1N1 w - - 0 1").IsInsufficientMaterial);
        Assert.True(Position.FromFen("8/8/2b5/4k3/8/8/8/4KB2 w - - 0 1").IsInsufficientMaterial); // same-colored bishops
        Assert.False(Position.FromFen("8/8/3b4/4k3/8/8/8/4KB2 w - - 0 1").IsInsufficientMaterial);
        Assert.False(Position.FromFen("8/8/8/4k3/8/8/8/4KNN1 w - - 0 1").IsInsufficientMaterial);
        Assert.True(Position.FromFen("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1").IsStalemate);

        var game = new Game();
        foreach (string san in new[] { "Nf3", "Nf6", "Ng1", "Ng8", "Nf3", "Nf6", "Ng1" }) Assert.True(game.TryPlaySan(san));
        Assert.Equal(GameStatus.Ongoing, game.Status);
        game.TryPlaySan("Ng8");
        Assert.Equal(GameStatus.ThreefoldRepetition, game.Status);
    }

    [Fact]
    public void GameFromUciMoves()
    {
        var game = Game.FromUci("e2e4 e7e5 g1f3 b8c6 f1b5 a7a6");
        Assert.Equal(new[] { "e4", "e5", "Nf3", "Nc6", "Bb5", "a6" }, game.SanMoves);
        Assert.Throws<FormatException>(() => Game.FromUci("e2e4 e2e4"));
    }

    [Theory]
    [InlineData("Nf3", "g1f3")]
    [InlineData("nf3", "g1f3")]
    [InlineData("e4", "e2e4")]
    [InlineData("e4!?", "e2e4")]
    [InlineData("g1f3", "g1f3")]
    [InlineData("E2E4", "e2e4")]
    public void ReadsTypedMovesFromTheStart(string typed, string uci)
    {
        Assert.Equal(uci, Position.Initial.ParseTyped(typed)?.ToUci());
    }

    [Fact]
    public void ReadsTypedCastlingAndRejectsNonsense()
    {
        var p = Position.FromFen("r3k2r/pppqbppp/2np1n2/4p3/2B1P1b1/2NP1N2/PPPBQPPP/R3K2R w KQkq - 0 1");
        foreach (var typed in new[] { "O-O", "0-0", "oo", "O-O+" })
            Assert.Equal("e1g1", p.ParseTyped(typed)?.ToUci());
        Assert.Equal("e1c1", p.ParseTyped("0-0-0")?.ToUci());
        Assert.Null(p.ParseTyped("Ke3"));
        Assert.Null(p.ParseTyped("hello"));
        Assert.Null(p.ParseTyped("   "));
        // Lower-case b is the b-pawn when that's legal, otherwise a bishop.
        Assert.Equal("b2b4", p.ParseTyped("b4")?.ToUci());
        Assert.Equal("c4b5", p.ParseTyped("bb5")?.ToUci());
    }
}
