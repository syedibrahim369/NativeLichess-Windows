using NativeLichess.Lichess.Tv;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Chess.Tests;

public class TvFeedTests
{
    private const string Featured = """
        {"t":"featured","d":{"id":"abcd1234","orientation":"black","players":[
          {"color":"white","user":{"name":"Alice","id":"alice","title":"GM"},"rating":2900,"seconds":180},
          {"color":"black","user":{"name":"Bob","id":"bob"},"rating":2850,"seconds":175}],
          "fen":"rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1"}}
        """;

    [Fact]
    public void FeaturedGameSetsPlayersAndPosition()
    {
        var tv = new TvFeedState(now: () => 0);
        Assert.True(tv.HandleLine(Featured.ReplaceLineEndings("")));

        Assert.Equal("abcd1234", tv.GameId);
        Assert.Equal(ChessColor.Black, tv.Orientation);
        Assert.Equal("Alice", tv.White!.DisplayName);
        Assert.Equal("GM", tv.White.Title);
        Assert.Equal(2850, tv.Black!.Rating);
        Assert.Equal(180, tv.SecondsLeft(ChessColor.White));
        Assert.False(tv.ClockRunning(ChessColor.White)); // no move seen yet
        Assert.Null(tv.LastMove);
    }

    [Fact]
    public void MovesUpdateThePositionAndRunTheClock()
    {
        long now = 0;
        var tv = new TvFeedState(now: () => now);
        tv.HandleLine(Featured.ReplaceLineEndings(""));

        tv.HandleLine("""{"t":"fen","d":{"fen":"rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1","lm":"e2e4","wc":178,"bc":175}}""");
        Assert.True(tv.LastUpdateWasMove);
        Assert.Equal("e2e4", tv.LastMove!.Value.ToUci());
        Assert.Equal(ChessColor.Black, tv.Position.SideToMove);
        Assert.True(tv.ClockRunning(ChessColor.Black));

        now = 2500;
        Assert.Equal(172.5, tv.SecondsLeft(ChessColor.Black));
        Assert.Equal(178, tv.SecondsLeft(ChessColor.White));

        // A jump (missed lines): shown without a last move.
        tv.HandleLine("""{"t":"fen","d":{"fen":"r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3","lm":"b8c6","wc":170,"bc":160}}""");
        Assert.False(tv.LastUpdateWasMove);
        Assert.Null(tv.LastMove);
        Assert.Equal(160, tv.SecondsLeft(ChessColor.Black));
    }

    [Fact]
    public void CastlingWrittenEitherWayIsRecognised()
    {
        var tv = new TvFeedState(now: () => 0);
        tv.HandleLine("""{"t":"featured","d":{"id":"x","orientation":"white","players":[],"fen":"r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1"}}""");
        tv.HandleLine("""{"t":"fen","d":{"fen":"r3k2r/8/8/8/8/8/8/R4RK1 b kq - 1 1","lm":"e1g1"}}""");
        Assert.True(tv.LastUpdateWasMove);
        Assert.True(tv.LastMove!.Value.IsCastle);
    }

    [Fact]
    public void JunkLinesAreIgnored()
    {
        var tv = new TvFeedState();
        Assert.False(tv.HandleLine("not json"));
        Assert.False(tv.HandleLine("""{"t":"fen"}"""));
        Assert.Equal(Position.Initial.BoardFen(), tv.Position.BoardFen());
    }

    [Fact]
    public void FollowsASingleGameStream()
    {
        var tv = new TvFeedState(now: () => 0);
        tv.SetOrientation(ChessColor.Black);
        Assert.True(tv.HandleGameStreamLine("""{"id":"ylT1wlD2","variant":{"key":"standard"},"speed":"blitz","players":{"white":{"user":{"name":"beatles_21","title":"IM","id":"beatles_21"},"rating":2676},"black":{"user":{"name":"chesshamster2020","id":"chesshamster2020"},"rating":2604}}}"""));
        Assert.Equal("ylT1wlD2", tv.GameId);
        Assert.Equal(ChessColor.Black, tv.Orientation);
        Assert.Equal("IM", tv.White!.Title);
        Assert.Equal(2604, tv.Black!.Rating);

        Assert.True(tv.HandleGameStreamLine("""{"fen":"rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1","wc":180,"bc":180}"""));
        Assert.True(tv.HandleGameStreamLine("""{"fen":"rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1","lm":"e2e4","wc":178,"bc":180}"""));
        Assert.True(tv.LastUpdateWasMove);
        Assert.Equal(178, tv.WhiteSeconds);
        Assert.Null(tv.Finished);
        Assert.False(tv.HandleGameStreamLine("not json"));
    }
}
