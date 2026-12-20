using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace NativeLichess.Services;

/// <summary>
/// User preferences, saved as JSON in %LOCALAPPDATA%\NativeLichess\settings.json.
/// (The app is unpackaged, so Windows.Storage.ApplicationData is not available.)
/// </summary>
public sealed class AppSettings : INotifyPropertyChanged
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NativeLichess", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private bool _loading;

    public static AppSettings Current { get; } = Load();

    public event PropertyChangedEventHandler? PropertyChanged;

    // Board
    public string BoardTheme { get; set => Set(ref field, value); } = "brown";
    public string PieceSet { get; set => Set(ref field, value); } = "cburnett";
    public bool ShowCoordinates { get; set => Set(ref field, value); } = true;
    public bool Sounds { get; set => Set(ref field, value); } = true;

    // Gameplay
    public bool ShowLegalMoves { get; set => Set(ref field, value); } = true;
    public bool AnimateMoves { get; set => Set(ref field, value); } = true;
    public bool AutoQueen { get; set => Set(ref field, value); }
    public bool Premoves { get; set => Set(ref field, value); } = true;
    public bool ConfirmMoves { get; set => Set(ref field, value); }
    public bool Notifications { get; set => Set(ref field, value); } = true;
    public bool ShowMaterial { get; set => Set(ref field, value); } = true;   // captured pieces and +N on the player bars

    // Analysis
    public bool CloudEval { get; set => Set(ref field, value); } = true;

    // Live engine analysis (see EngineSettings): lines 1–5, depth (0 = unlimited), threads (0 = half the cores, at most 8)
    public int EngineLines { get; set => Set(ref field, value); } = NativeLichess.Lichess.Engine.EngineSettings.DefaultLines;
    public int EngineDepth { get; set => Set(ref field, value); } = NativeLichess.Lichess.Engine.EngineSettings.DefaultDepth;
    public int EngineThreads { get; set => Set(ref field, value); }

    // Puzzles
    public string PuzzleTheme { get; set => Set(ref field, value); } = "mix";
    public string PuzzleDifficulty { get; set => Set(ref field, value); } = "normal";

    // Timed puzzles: personal bests (kept on this PC only)
    public int RaceMode { get; set => Set(ref field, value); }          // 0 = timed, 1 = streak
    public int RaceDuration { get; set => Set(ref field, value); } = 180;
    public int RaceBest180 { get; set => Set(ref field, value); }
    public int RaceBest300 { get; set => Set(ref field, value); }
    public int StreakBest { get; set => Set(ref field, value); }

    // Game review: 0 = fast, 1 = normal, 2 = deep
    public int ReviewDepth { get; set => Set(ref field, value); } = 1;

    // Opening explorer: "masters" or "lichess"
    public string ExplorerSource { get; set => Set(ref field, value); } = "masters";

    // Training (kept on this PC only)
    public int CoordinateMode { get; set => Set(ref field, value); }       // 0 = find the square, 1 = name it
    public int CoordinateSide { get; set => Set(ref field, value); }       // 0 = white, 1 = black, 2 = random
    public int CoordinateBestFind { get; set => Set(ref field, value); }
    public int CoordinateBestName { get; set => Set(ref field, value); }
    public string EndgamesDone { get; set => Set(ref field, value); } = ""; // comma-separated ids

    // Updates
    public bool CheckForUpdates { get; set => Set(ref field, value); } = true;
    public bool PgnAssociationAsked { get; set => Set(ref field, value); }   // asked once whether to open .pgn files
    public long LastUpdateCheck { get; set => Set(ref field, value); }   // Unix seconds

    // Stockfish on this PC
    public bool PlayOffline { get; set => Set(ref field, value); }
    public string? OfflineGame { get; set => Set(ref field, value); }   // an unfinished game, as JSON

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        if (_loading) return;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        Save();
    }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = new AppSettings { _loading = true };
                using var stream = File.OpenRead(FilePath);
                using var doc = JsonDocument.Parse(stream);
                // Copy known properties one by one so a damaged or older file never loses everything.
                foreach (var prop in typeof(AppSettings).GetProperties())
                {
                    if (!prop.CanWrite || !doc.RootElement.TryGetProperty(prop.Name, out var value)) continue;
                    try { prop.SetValue(settings, value.Deserialize(prop.PropertyType)); }
                    catch (JsonException) { }
                }
                settings._loading = false;
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new AppSettings();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
