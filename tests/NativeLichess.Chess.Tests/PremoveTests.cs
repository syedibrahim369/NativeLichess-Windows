using NativeLichess.Chess;

namespace NativeLichess.Chess.Tests;

public class PremoveTests
{
    [Fact]
    public void SlidersIgnoreBlockersAndPawnsCanAlwaysPremoveDiagonally()
    {
        // White to move, but black is premoving.
        var p = Position.Initial;
        var rook = p.PremoveDestinations(Squares.Parse("a8"));
        Assert.Contains(Squares.Parse("a1"), rook);
        Assert.Contains(Squares.Parse("h8"), rook);
        Assert.Equal(14, rook.Count);

        var pawn = p.PremoveDestinations(Squares.Parse("e7"));
        Assert.Equal(
            new[] { "d6", "e5", "e6", "f6" },
            pawn.Select(Squares.Name).OrderBy(s => s).ToArray());
    }

    [Fact]
    public void KingCanPremoveCastling()
    {
        var p = Position.FromFen("r3k2r/8/8/8/8/8/8/R3K2R b KQkq - 0 1");
        var dests = p.PremoveDestinations(Squares.Parse("e1")).Select(Squares.Name).ToList();
        Assert.Contains("g1", dests);
        Assert.Contains("c1", dests);
        Assert.Contains("h1", dests);
    }

    [Fact]
    public void ResolvesOrDropsPremoves()
    {
        var p = Position.Initial;
        Assert.Equal(p.ParseUci("e2e4"), p.ResolvePremove(Squares.Parse("e2"), Squares.Parse("e4")));
        Assert.Null(p.ResolvePremove(Squares.Parse("e2"), Squares.Parse("d3"))); // no capture there

        var promo = Position.FromFen("7k/P7/8/8/8/8/8/K7 w - - 0 1");
        Assert.Equal(PieceType.Queen, promo.ResolvePremove(Squares.Parse("a7"), Squares.Parse("a8"))!.Value.Promotion);
    }
}
