using Windows.UI;

namespace NativeLichess.Board;

/// <summary>Board color themes, the same set and colors as the macOS app.</summary>
public sealed record BoardTheme(string Id, string Name, Color Light, Color Dark)
{
    public static readonly IReadOnlyList<BoardTheme> All =
    [
        new("brown", "Brown", Hex(0xF0D9B5), Hex(0xB58863)),
        new("wood", "Wood", Hex(0xE9C99A), Hex(0xA5703F)),
        new("blue", "Blue", Hex(0xDEE3E6), Hex(0x8CA2AD)),
        new("ice", "Ice", Hex(0xE4EEF5), Hex(0x8FB2CC)),
        new("green", "Green", Hex(0xFFFFDD), Hex(0x86A666)),
        new("olive", "Olive", Hex(0xE3E2C9), Hex(0x8B9160)),
        new("gray", "Gray", Hex(0xDCDCDC), Hex(0x8F8F8F)),
        new("purple", "Purple", Hex(0xE6E0F0), Hex(0x9F90B0)),
        new("coral", "Coral", Hex(0xF3E6DA), Hex(0xD28A6F)),
        new("night", "Night", Hex(0x9AA5B4), Hex(0x4F5B6C)),
    ];

    public static BoardTheme Find(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public static Color Hex(uint rgb, double opacity = 1) =>
        Color.FromArgb((byte)Math.Round(opacity * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
