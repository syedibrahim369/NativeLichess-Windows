using NativeLichess.Chess;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class BoardEditorTests
{
    [Fact]
    public void Chess960StartsMatchTheOfflineGames()
    {
        for (int n = 0; n < 960; n++)
            Assert.Equal(NativeLichess.Lichess.Engine.OfflineGame.Chess960Start(n).BoardFen(), PositionSetup.Chess960Start(n).BoardFen());
        Assert.Equal(Position.StartFen, PositionSetup.Chess960Fen(518));
    }

    [Fact]
    public void Chess960SetupsKeepTheirCastling()
    {
        // Number 0: bbqnnrkr, king on g1 with rooks on f1 and h1.
        var setup = PositionSetup.Chess960Start(0);
        Assert.True(setup.Chess960);
        Assert.True(setup.CanCastle(Color.White, true) && setup.CanCastle(Color.White, false));
        var position = setup.ToPosition();
        Assert.NotNull(position);
        Assert.True(position!.IsChess960);
        Assert.True(position.CanCastle(Color.White, true) && position.CanCastle(Color.Black, false));

        // Read back from its FEN (and from Shredder letters), the rights are still there.
        var again = PositionSetup.FromFen(position.ToFen());
        Assert.True(again.Chess960);
        Assert.Equal(position.ToFen(), again.ToPosition()!.ToFen());
        var shredder = PositionSetup.FromFen("bbqnnrkr/pppppppp/8/8/8/8/PPPPPPPP/BBQNNRKR w HFhf - 0 1");
        Assert.True(shredder.Chess960 && shredder.WhiteKingside && shredder.BlackQueenside);

        // A standard setup still needs the king on e1.
        var standard = PositionSetup.Start();
        Assert.False(standard.Chess960);
        standard[Squares.Parse("e1")] = Piece.Empty;
        standard[Squares.Parse("f1")] = new Piece(PieceType.King, Color.White);
        Assert.False(standard.CanCastle(Color.White, true));
    }
}
