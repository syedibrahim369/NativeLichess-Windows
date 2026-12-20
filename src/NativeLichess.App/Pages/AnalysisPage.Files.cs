using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;
using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Files;
using Windows.ApplicationModel.DataTransfer;
using NativeLichess.Services;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>The Analysis board's "More" menu: PGN files, setting up a position, playing on against Stockfish.</summary>
public sealed partial class AnalysisPage
{
    private bool _dialogOpen;

    private void InitExtras()
    {
        MoveInput.PositionSource = () => Current;
        MoveInput.MoveEntered += (_, move) => OnMovePlayed(this, move);
    }

    /// <summary>Puts a game on the board (cancelling any review of the previous one).</summary>
    private void LoadGame(Game game, string? title, int ply)
    {
        CancelReview();
        _review = null;
        _game = game;
        _ply = Math.Clamp(ply, 0, game.PlyCount);
        TitleText.Text = title ?? "Analysis board";
        Refresh(animate: false);
    }

    private static string? TitleFromHeaders(Game game)
    {
        string? white = game.Headers.GetValueOrDefault("White"), black = game.Headers.GetValueOrDefault("Black");
        bool known(string? s) => s is { Length: > 0 } && s != "?";
        return known(white) || known(black) ? $"{(known(white) ? white : "?")} vs {(known(black) ? black : "?")}" : null;
    }

    // ------------------------------------------------------------------ PGN files

    private async void OnOpenPgnFile(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is not MainWindow window || _dialogOpen) return;
        var picker = new FileOpenPicker(window.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".pgn");
        picker.FileTypeFilter.Add(".txt");
        var picked = await picker.PickSingleFileAsync();
        if (picked is null) return;
        await OpenPgnFileAsync(picked.Path);
    }

    /// <summary>Opens a PGN file (picked, dropped, or sent by Explorer), asking which game if it has several.</summary>
    public async Task OpenPgnFileAsync(string path)
    {
        if (_dialogOpen) return;
        string text;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 20_000_000)
            {
                Show("That file is too large to open (over 20 MB).", InfoBarSeverity.Error);
                return;
            }
            text = await File.ReadAllTextAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show("Couldn't read the file: " + ex.Message, InfoBarSeverity.Error);
            return;
        }
        await OpenPgnTextAsync(text, Path.GetFileName(path), Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Opens PGN text with one or more games; <paramref name="source"/> names it in messages.</summary>
    private async Task OpenPgnTextAsync(string text, string source, string? fallbackTitle)
    {
        await WhenLoadedAsync(); // dialogs need the page on screen
        var games = Pgn.SplitGames(text);
        if (games.Count == 0)
        {
            Show($"{source} has no games in it.", InfoBarSeverity.Warning);
            return;
        }
        int index = 0;
        if (games.Count > 1)
        {
            var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
            foreach (var (g, i) in games.Select((g, i) => (g, i)).Take(2000)) list.Items.Add($"{i + 1}. {Pgn.Describe(g)}");
            list.SelectedIndex = 0;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"{source} has {games.Count} games",
                Content = list,
                PrimaryButtonText = "Open",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            bool doubleTapped = false;
            list.DoubleTapped += (_, _) => { doubleTapped = true; dialog.Hide(); };
            _dialogOpen = true;
            ContentDialogResult answer;
            try { answer = await dialog.ShowAsync(); }
            catch (System.Runtime.InteropServices.COMException) { return; } // another dialog is open
            finally { _dialogOpen = false; }
            if ((answer != ContentDialogResult.Primary && !doubleTapped) || list.SelectedIndex < 0) return;
            index = list.SelectedIndex;
        }

        try
        {
            var game = Pgn.Parse(games[index]);
            Tabs.SelectedIndex = 0;
            ShowTab();
            LoadGame(game, TitleFromHeaders(game) ?? fallbackTitle, 0);
            Board.Orientation = ChessColor.White;
            Refresh(animate: false);
            Show($"Opened {(games.Count > 1 ? $"game {index + 1} of {games.Count}" : source)}: {game.PlyCount} moves. Use the arrow keys to step through it.", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
        {
            Show("Couldn't read that game: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    private Task WhenLoadedAsync()
    {
        if (IsLoaded && XamlRoot is not null) return Task.CompletedTask;
        var loaded = new TaskCompletionSource();
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            loaded.TrySetResult();
        }
        Loaded += OnLoaded;
        return loaded.Task;
    }

    // ------------------------------------------------------------------ drag and drop

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Open on the analysis board";
        }
    }

    /// <summary>A .pgn file, or PGN or FEN text, dropped onto the board.</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                deferral.Complete();
                deferral = null;
                if (items.OfType<Windows.Storage.IStorageFile>().FirstOrDefault(f => BoardImport.CanOpen(f.Path)) is { } file)
                    await OpenPgnFileAsync(file.Path);
                else
                    Show("Drop a .pgn file to open it here.", InfoBarSeverity.Warning);
            }
            else if (e.DataView.Contains(StandardDataFormats.Text))
            {
                string text = await e.DataView.GetTextAsync();
                deferral.Complete();
                deferral = null;
                if (BoardImport.Fen(text) is Position position)
                {
                    LoadGame(new Game(position), null, 0);
                    Board.Orientation = position.SideToMove;
                    Refresh(animate: false);
                    Show("Position opened.", InfoBarSeverity.Success);
                }
                else
                {
                    await OpenPgnTextAsync(text, "The dropped text", null);
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
        {
            Show("Couldn't open what was dropped: " + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            deferral?.Complete();
        }
    }
    private async void OnSavePgnFile(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is not MainWindow window) return;
        string name = TitleText.Text is { Length: > 0 } t && t != "Analysis board" ? t : $"Analysis {DateTime.Now:yyyy-MM-dd HHmm}";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        var picker = new FileSavePicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = name,
            DefaultFileExtension = ".pgn",
        };
        picker.FileTypeChoices.Add("PGN", [".pgn"]);
        var picked = await picker.PickSaveFileAsync();
        if (picked is null) return;
        try
        {
            if (!_game.Headers.ContainsKey("Date")) _game.Headers["Date"] = DateTime.Now.ToString("yyyy.MM.dd");
            await File.WriteAllTextAsync(picked.Path, _game.ToPgn(), new UTF8Encoding(false));
            Show($"Saved {Path.GetFileName(picked.Path)}.", InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show("Couldn't save the file: " + ex.Message, InfoBarSeverity.Error);
        }
    }

    // ------------------------------------------------------------------ set up / play on

    private void OnEditPosition(object sender, RoutedEventArgs e) =>
        App.MainWindow?.OpenBoardEditor(new BoardEditorRequest(Current.ToFen(), Board.Orientation));

    private async void OnPlayFromHere(object sender, RoutedEventArgs e)
    {
        var position = Current;
        if (!OfflinePlay.EngineAvailable)
        {
            Show("Stockfish isn't installed, so you can't play against it here.", InfoBarSeverity.Warning);
            return;
        }
        if (position.LegalMoves.Count == 0)
        {
            Show("The game is over in this position.", InfoBarSeverity.Warning);
            return;
        }
        if (PlayService.Current.EngineLocked)
        {
            Show("Finish your game against a person first.", InfoBarSeverity.Warning);
            return;
        }
        if (OfflinePlay.Current is { IsOver: false } && !_dialogOpen)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Start a new game against Stockfish?",
                Content = "Your unfinished offline game will be deleted.",
                PrimaryButtonText = "Play from here",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            _dialogOpen = true;
            try { if (await dialog.ShowAsync() != ContentDialogResult.Primary) return; }
            finally { _dialogOpen = false; }
        }
        // You play the side to move, at the level last chosen in the Play lobby.
        OfflinePlay.Start(new OfflineGame(position, position.SideToMove, PlayService.Current.AiLevel));
        App.MainWindow?.OpenOfflineGame();
    }
}
