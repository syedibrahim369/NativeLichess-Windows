using NativeLichess.Chess;

namespace NativeLichess.Lichess.Training;

public enum EndgameGoal { Win, Draw }

/// <summary>An endgame to practise against Stockfish: you play the side to move.</summary>
public sealed record EndgamePractice(string Id, string Group, string Name, string Fen, EndgameGoal Goal, string Tip)
{
    public Position Start => Position.FromFen(Fen);

    public Color PlayerColor => Start.SideToMove;

    public string GoalText => Goal == EndgameGoal.Win ? "Win the game" : "Hold the draw";

    /// <summary>Whether a finished game met the goal: checkmate for a win; any draw (or a win) for a draw.</summary>
    public bool Achieved(Game game, Color player)
    {
        bool playerMated = game.Status == GameStatus.Checkmate && game.Current.SideToMove != player;
        if (Goal == EndgameGoal.Win) return playerMated;
        return playerMated || game.Status is GameStatus.Stalemate or GameStatus.InsufficientMaterial
            or GameStatus.FiftyMoveRule or GameStatus.ThreefoldRepetition;
    }
}

/// <summary>The endgame practice positions, from basic checkmates to classic rook endings.</summary>
public static class Endgames
{
    public static readonly IReadOnlyList<EndgamePractice> All =
    [
        new("kq-k", "Basic checkmates", "Queen against king", "8/8/8/4k3/8/8/8/3QK3 w - - 0 1", EndgameGoal.Win,
            "Use the queen to box the king in, a knight's move away, then bring your king up. Watch out for stalemate."),
        new("kr-k", "Basic checkmates", "Rook against king", "8/8/8/4k3/8/8/8/R3K3 w - - 0 1", EndgameGoal.Win,
            "Cut the king off along a rank or file, take the opposition with your king, and check when the kings face each other."),
        new("kbb-k", "Basic checkmates", "Two bishops", "8/8/8/4k3/8/8/8/2B1KB2 w - - 0 1", EndgameGoal.Win,
            "Side by side, the bishops make a wall the king can't cross. Push it to a corner with your king's help."),
        new("kbn-k", "Basic checkmates", "Bishop and knight", "8/8/8/4k3/8/8/8/1N2KB2 w - - 0 1", EndgameGoal.Win,
            "The hardest basic mate: you can only mate in a corner your bishop controls. Learn the W manoeuvre with the knight."),
        new("kp-k", "Pawn endings", "King in front of the pawn", "4k3/8/4K3/4P3/8/8/8/8 w - - 0 1", EndgameGoal.Win,
            "With your king on the sixth rank ahead of the pawn, it's a win whoever moves. Take the opposition when you need to."),
        new("kp-k-key", "Pawn endings", "Reach the key squares", "8/8/3k4/8/8/3K4/3P4/8 w - - 0 1", EndgameGoal.Win,
            "Lead with the king, not the pawn: get your king two ranks ahead of the pawn before pushing it."),
        new("kp-k-def", "Pawn endings", "Opposition to draw", "8/8/8/3k4/8/3P4/3K4/8 b - - 0 1", EndgameGoal.Draw,
            "Stay in front of the pawn. When the kings face each other with one square between them, it's your opponent who must give way."),
        new("lucena", "Rook endings", "Lucena position", "1K1k4/1P6/8/8/8/8/r7/2R5 w - - 0 1", EndgameGoal.Win,
            "Build a bridge: bring your rook to the fourth rank so it can block the checks once your king steps out."),
        new("philidor", "Rook endings", "Philidor position", "3k4/8/r7/3PK3/8/8/8/7R b - - 0 1", EndgameGoal.Draw,
            "Keep your rook on your third rank until the pawn advances, then check the king from behind."),
        new("q-vs-p", "Queen endings", "Queen against a pawn on the seventh", "8/8/8/8/8/1K6/3pk3/7Q w - - 0 1", EndgameGoal.Win,
            "Check and pin until the enemy king has to stand in front of its pawn, then bring your king one step closer."),
    ];

    public static EndgamePractice? Find(string? id) => All.FirstOrDefault(e => e.Id == id);
}
