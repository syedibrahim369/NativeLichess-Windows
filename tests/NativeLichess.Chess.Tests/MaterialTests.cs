using NativeLichess.Chess;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class MaterialTests
{
    private static readonly PieceType P = PieceType.Pawn, N = PieceType.Knight, B = PieceType.Bishop, R = PieceType.Rook, Q = PieceType.Queen;

    private static Position Play(params string[] san)
    {
        var position = Position.Initial;
        foreach (string move in san) position = position.Play(position.ParseSan(move) ?? throw new ArgumentException(move));
        return position;
    }

    [Fact]
    public void NothingIsCapturedAtTheStart()
    {
        var material = Material.Of(Position.Initial);
        Assert.Empty(material.CapturedByWhite);
        Assert.Empty(material.CapturedByBlack);
        Assert.Equal(39, material.WhiteMaterial);
        Assert.Equal(39, material.BlackMaterial);
        Assert.Equal(0, material.Lead(Color.White));
        Assert.Equal(0, material.Lead(Color.Black));
    }

    [Fact]
    public void CapturesShowForTheSideThatMadeThem()
    {
        // 1. e4 d5 2. exd5 Qxd5 3. Nc3 Qa5 4. Nf3 Nf6 5. Bc4 Bg4 6. Bxf7+ Kxf7: white won a pawn and lost a bishop.
        var position = Play("e4", "d5", "exd5", "Qxd5", "Nc3", "Qa5", "Nf3", "Nf6", "Bc4", "Bg4", "Bxf7+", "Kxf7");
        var material = Material.Of(position);
        Assert.Equal([P, P], material.CapturedByWhite);
        Assert.Equal([P, B], material.CapturedByBlack);
        Assert.Equal(0, material.Lead(Color.White));
        Assert.Equal(2, material.Lead(Color.Black));
        Assert.Equal([P, B], material.CapturedBy(Color.Black));
    }

    [Fact]
    public void APromotionIsNotACapturedPawn()
    {
        // White has promoted a pawn and still has its first queen: seven pawns and two queens, nothing lost.
        var promoted = Position.FromFen("1nbqkbnr/Qppppppp/8/8/8/8/PPP1PPPP/RNBQKBNR b KQk - 0 6");
        var material = Material.Of(promoted);
        Assert.Equal([P, R], material.CapturedByWhite); // the a-pawn and the a8 rook it took on the way
        Assert.Empty(material.CapturedByBlack);
        Assert.Equal(39 - 1 + 9, material.WhiteMaterial);
        Assert.Equal(39 - 1 - 5, material.BlackMaterial);
        Assert.Equal(14, material.Lead(Color.White));
    }

    [Fact]
    public void LosingAPromotedPieceCostsThePawn()
    {
        // White's h-pawn became a queen that black then took: the same as losing the pawn.
        var position = Position.FromFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPP1/RNBQKBNR w KQkq - 0 1");
        var material = Material.Of(position);
        Assert.Equal([P], material.CapturedByBlack);
        Assert.Equal(1, material.Lead(Color.Black));
        // An underpromotion that is still on the board shows nothing.
        var knights = Material.Of(Position.FromFen("rnbqkbnr/pppppppp/8/8/8/5N2/1PPPPPPP/RNBQKBNR w KQkq - 0 1"));
        Assert.Empty(knights.CapturedByBlack); // three knights and seven pawns: the a-pawn became a knight
    }

    [Fact]
    public void ExtraPiecesFromSeveralPromotionsDontGoNegative()
    {
        // Black has three queens and no pawns: two promotions, six pawns missing.
        var position = Position.FromFen("4k3/8/8/8/8/8/qqq5/4K3 w - - 0 1");
        var material = Material.Of(position);
        Assert.Equal([P, P, P, P, P, P, N, N, B, B, R, R], material.CapturedByWhite);
        Assert.Equal(27, material.BlackMaterial);
        Assert.Equal(0, material.WhiteMaterial);
        Assert.Equal(27, material.Lead(Color.Black));
    }

    [Theory]
    [InlineData(PieceType.Pawn, 1)]
    [InlineData(PieceType.Knight, 3)]
    [InlineData(PieceType.Bishop, 3)]
    [InlineData(PieceType.Rook, 5)]
    [InlineData(PieceType.Queen, 9)]
    [InlineData(PieceType.King, 0)]
    public void PieceValues(PieceType type, int value) => Assert.Equal(value, Material.Value(type));
}
