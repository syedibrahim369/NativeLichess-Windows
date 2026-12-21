using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using NativeLichess.Chess;
using NativeLichess.Lichess.Files;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>The Analysis board's menu commands: clipboard, board pictures, the engine, explorer and review.</summary>
public sealed partial class AnalysisPage
{
    // ------------------------------------------------------------------ clipboard

    /// <summary>Opens a FEN or PGN from the clipboard (Ctrl+Shift+V).</summary>
    private async void OnPasteGame(object sender, RoutedEventArgs e)
    {
        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text))
        {
            Show("The clipboard has no FEN or PGN in it.", InfoBarSeverity.Warning);
            return;
        }
        string text;
        try { text = await content.GetTextAsync(); }
        catch (System.Runtime.InteropServices.COMException) { return; }
        await OpenTextAsync(text, "The clipboard");
    }

    /// <summary>Opens text that is a FEN (a position) or PGN (one or more games).</summary>
    private async Task OpenTextAsync(string text, string source)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Show($"{source} is empty.", InfoBarSeverity.Warning);
            return;
        }
        if (BoardImport.Fen(text) is Position position)
        {
            LoadGame(new Game(position), null, 0);
            Board.Orientation = position.SideToMove;
            Refresh(animate: false);
            Show("Position opened.", InfoBarSeverity.Success);
            return;
        }
        await OpenPgnTextAsync(text, source, null);
    }

    // ------------------------------------------------------------------ board pictures

    /// <summary>The board as it is on screen (with arrows and highlights), as a PNG.</summary>
    private async Task<InMemoryRandomAccessStream> BoardPngAsync()
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(Board);
        var pixels = await bitmap.GetPixelsAsync();
        var png = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        double dpi = 96 * (XamlRoot?.RasterizationScale ?? 1);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, dpi, dpi, pixels.ToArray());
        await encoder.FlushAsync();
        png.Seek(0);
        return png;
    }

    private async void OnCopyBoardImage(object sender, RoutedEventArgs e)
    {
        try
        {
            var png = await BoardPngAsync();
            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(png));
            Clipboard.SetContent(package);
            Clipboard.Flush(); // keep it after the app closes
            Show("Board image copied.", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Show("Couldn't copy the board: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void OnSaveBoardImage(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is not MainWindow window) return;
        var picker = new FileSavePicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = BoardImageName(),
        };
        picker.FileTypeChoices.Add("PNG image", [".png"]);
        var picked = await picker.PickSaveFileAsync();
        if (picked is null) return;
        try
        {
            using var png = await BoardPngAsync();
            await using (var file = File.Create(picked.Path))
                await png.AsStreamForRead().CopyToAsync(file);
            Show($"Saved {Path.GetFileName(picked.Path)}.", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Show("Couldn't save the board: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>"Carlsen vs Nepo, move 24" or "Position 2026-12-21 1830".</summary>
    private string BoardImageName()
    {
        string title = TitleText.Text is { Length: > 0 } t && t != "Analysis board" ? t : $"Position {DateTime.Now:yyyy-MM-dd HHmm}";
        if (_ply > 0) title += $", move {(_ply + 1) / 2}";
        foreach (char bad in Path.GetInvalidFileNameChars()) title = title.Replace(bad, '-');
        return title;
    }

    // ------------------------------------------------------------------ engine, explorer, review

    private void OnToggleEngineMenu(object sender, RoutedEventArgs e) => EvalToggle.IsOn = !EvalToggle.IsOn;

    private void UpdateEngineMenuItem() =>
        EngineMenuItem.Text = EvalToggle.IsOn ? "Turn engine off" : "Turn engine on";

    private void OnShowExplorer(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedIndex = ExplorerTab;
        ShowTab();
    }

    private void OnStartReviewMenu(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedIndex = ReviewTab;
        ShowTab();
        if (_reviewRun is null) _ = StartReviewAsync();
    }
}
