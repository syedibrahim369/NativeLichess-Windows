using NativeLichess.Chess;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class PositionSetupTests
{
    [Fact]
    public void StartPositionRoundTrips()
    {
        var s = PositionSetup.Start();
        Assert.Equal(Position.StartFen, s.ToFen());
        Assert.Null(s.Problem());
        Assert.NotNull(s.ToPosition());
    }

    [Fact]
    public void CastlingNeedsKingAndRookAtHome()
    {
        var s = PositionSetup.Start();
        s[Squares.Parse("h1")] = Piece.Empty;
        Assert.False(s.CanCastle(Color.White, kingside: true));
        Assert.StartsWith("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBN1 w Qkq", s.ToFen());
        s.WhiteQueenside = false;
        s.BlackKingside = s.BlackQueenside = false;
        Assert.Contains(" w - - ", s.ToFen());
    }

    [Fact]
    public void ReportsWhatIsWrong()
    {
        var s = PositionSetup.Empty();
        Assert.Equal("White needs a king.", s.Problem());
        s[Squares.Parse("e1")] = new Piece(PieceType.King, Color.White);
        Assert.Equal("Black needs a king.", s.Problem());
        s[Squares.Parse("e8")] = new Piece(PieceType.King, Color.Black);
        Assert.Null(s.Problem());

        s[Squares.Parse("a8")] = new Piece(PieceType.Pawn, Color.White);
        Assert.Equal("Pawns can't stand on the first or last rank.", s.Problem());
        s[Squares.Parse("a8")] = Piece.Empty;

        // White to move while Black is in check from a rook: impossible.
        s[Squares.Parse("e4")] = new Piece(PieceType.Rook, Color.White);
        Assert.Equal("Black is in check, but it's White's move.", s.Problem());
        s.SideToMove = Color.Black;
        Assert.Null(s.Problem());
        Assert.True(s.ToPosition()!.IsCheck);

        s[Squares.Parse("d1")] = new Piece(PieceType.King, Color.White);
        Assert.Equal("White has more than one king.", s.Problem());
    }

    [Fact]
    public void ReadsABoardOnlyFen()
    {
        var s = PositionSetup.FromFen("8/8/8/4k3/8/8/8/4K2R");
        Assert.Equal(Color.White, s.SideToMove);
        Assert.Equal("8/8/8/4k3/8/8/8/4K2R w - - 0 1", s.ToFen());
        s.WhiteKingside = true;
        Assert.Equal("8/8/8/4k3/8/8/8/4K2R w K - 0 1", s.ToFen());
        Assert.Throws<FenException>(() => PositionSetup.FromFen("8/8/8"));
    }
}
