using NativeLichess.Lichess.Engine;

namespace NativeLichess.Services;

/// <summary>
/// The game against Stockfish on this PC. It is saved after every change, so an unfinished game can be
/// resumed from the Play lobby, also after the app restarts.
/// </summary>
public static class OfflinePlay
{
    /// <summary>The unfinished (or just finished) game, if any.</summary>
    public static OfflineGame? Current { get; private set; } = OfflineGame.Restore(AppSettings.Current.OfflineGame);

    /// <summary>True while the game is on screen in the Play section (false: the lobby shows).</summary>
    public static bool Showing { get; set; }

    public static bool EngineAvailable => File.Exists(UciEngine.DefaultPath);

    public static void Start(OfflineGame game)
    {
        Current = game;
        Showing = true;
        Save();
    }

    public static void Save() => AppSettings.Current.OfflineGame = Current?.Save();

    /// <summary>Forgets the game (when it's abandoned, or finished and left).</summary>
    public static void Close()
    {
        Current = null;
        Showing = false;
        AppSettings.Current.OfflineGame = null;
    }
}
