using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NativeLichess.Chess;
using Windows.Storage.Streams;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Board;

/// <summary>
/// A look for the chess pieces: one of the SVG sets in Assets/Pieces (the same sets as the
/// macOS app, from lichess.org), or the Unicode chess symbols drawn as text.
/// </summary>
public sealed record PieceSet(string Id, string Name)
{
    public const string SymbolsId = "symbols";

    public static readonly IReadOnlyList<PieceSet> All =
    [
        new("cburnett", "Classic"),
        new("merida", "Merida"),
        new("chessnut", "Chessnut"),
        new("fantasy", "Fantasy"),
        new("spatial", "Spatial"),
        new(SymbolsId, "Symbols"),
    ];

    public static PieceSet Find(string? id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];

    public bool IsSymbols => Id == SymbolsId;

    /// <summary>
    /// Pixel size the SVGs are drawn at. The board lays pieces out at 100 units and is then scaled
    /// to fit the window, so draw them well above that to stay sharp on large and high-DPI screens.
    /// </summary>
    private const int RasterSize = 320;

    private static readonly Dictionary<string, SvgImageSource?> Cache = [];

    /// <summary>
    /// The picture for a piece, shared by every board (null for the symbols set, or if the file
    /// is missing). Must be called on the UI thread.
    /// </summary>
    public ImageSource? Image(Piece piece)
    {
        if (IsSymbols) return null;
        string name = (piece.Color == ChessColor.White ? "w" : "b") + Letter(piece.Type);
        string key = Id + "/" + name;
        if (Cache.TryGetValue(key, out var cached)) return cached;

        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Pieces", Id, name + ".svg");
        SvgImageSource? source = null;
        if (File.Exists(path))
        {
            source = new SvgImageSource { RasterizePixelWidth = RasterSize, RasterizePixelHeight = RasterSize };
            _ = LoadAsync(source, path);
        }
        Cache[key] = source;
        return source;
    }

    private static async Task LoadAsync(SvgImageSource source, string path)
    {
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            await source.SetSourceAsync(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Leaves the square empty for this piece; the symbols set always works.
        }
    }

    private static char Letter(PieceType type) => type switch
    {
        PieceType.King => 'K',
        PieceType.Queen => 'Q',
        PieceType.Rook => 'R',
        PieceType.Bishop => 'B',
        PieceType.Knight => 'N',
        _ => 'P',
    };
}
