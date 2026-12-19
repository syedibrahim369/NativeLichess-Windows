using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;

namespace NativeLichess.Pages;

/// <summary>The opening explorer tab: moves played from the position in master or Lichess games.</summary>
public sealed partial class AnalysisPage
{
    private const int ExplorerTab = 1, ReviewTab = 2;
    private const int MaxCachedExplorer = 300;
    private readonly Dictionary<string, ExplorerResult> _explorerCache = [];
    private CancellationTokenSource? _explorerFetch;

    private static readonly SolidColorBrush WhiteWins = new(NativeLichess.Board.BoardTheme.Hex(0xF2F2F2));
    private static readonly SolidColorBrush DrawBrush = new(NativeLichess.Board.BoardTheme.Hex(0xA0A0A0));
    private static readonly SolidColorBrush BlackWins = new(NativeLichess.Board.BoardTheme.Hex(0x3A3836));

    private void InitExplorer()
    {
        ExplorerSourcePicker.Items = ["Masters", "Lichess"];
        ExplorerSourcePicker.SelectedIndex = AppSettings.Current.ExplorerSource == "lichess" ? 1 : 0;
        ExplorerSourcePicker.SelectionChanged += (_, i) =>
        {
            AppSettings.Current.ExplorerSource = i == 1 ? "lichess" : "masters";
            UpdateExplorer();
        };
    }

    private bool ExplorerShown => Tabs.SelectedIndex == ExplorerTab;

    /// <summary>The source asked for, falling back to Masters when signed out (Lichess games need a token).</summary>
    private static ExplorerSource EffectiveSource =>
        AppSettings.Current.ExplorerSource == "lichess" && AccountService.Current.IsSignedIn ? ExplorerSource.Lichess : ExplorerSource.Masters;

    /// <summary>Shows the explorer for the position on the board (when its tab is open).</summary>
    private void UpdateExplorer()
    {
        _explorerFetch?.Cancel();
        _explorerFetch = null;
        if (!ExplorerShown) return;
        ExplorerBusy.IsActive = false;

        if (EngineLocked)
        {
            ShowExplorerMessage("The explorer is off while you're playing a game against a person.");
            return;
        }
        var position = Current;
        if (position.IsChess960)
        {
            ShowExplorerMessage("The opening explorer covers standard chess only.");
            return;
        }

        bool wantsLichess = AppSettings.Current.ExplorerSource == "lichess";
        SetExplorerNote(wantsLichess && !AccountService.Current.IsSignedIn
            ? "Sign in to see games from the Lichess database. Showing master games."
            : null);

        var source = EffectiveSource;
        string fen = position.ToFen();
        string key = source + "|" + fen;
        if (_explorerCache.TryGetValue(key, out var cached))
        {
            RenderExplorer(position, source, cached);
            return;
        }
        ExplorerBusy.IsActive = true;
        var cts = _explorerFetch = new CancellationTokenSource();
        _ = FetchExplorerAsync(position, source, fen, key, cts);
    }

    private async Task FetchExplorerAsync(Position position, ExplorerSource source, string fen, string key, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(250, cts.Token); // wait until the user stops stepping through moves
            var result = await Client.ExplorerAsync(source, fen, cts.Token);
            if (_explorerCache.Count >= MaxCachedExplorer) _explorerCache.Clear();
            _explorerCache[key] = result;
            if (!cts.IsCancellationRequested) RenderExplorer(position, source, result);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (cts.IsCancellationRequested) return;
            ShowExplorerMessage(ex.StatusCode switch
            {
                401 => "Lichess didn't accept your sign-in for the explorer. Sign in again in Settings, or switch to Masters.",
                429 => "Lichess is busy. Try again in a minute.",
                _ => "Couldn't load the explorer: " + ex.ShortMessage,
            });
        }
        finally
        {
            if (_explorerFetch == cts) ExplorerBusy.IsActive = false;
        }
    }

    private void SetExplorerNote(string? note)
    {
        ExplorerNote.Text = note ?? "";
        ExplorerNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowExplorerMessage(string message)
    {
        ExplorerBusy.IsActive = false;
        SetExplorerNote(message);
        ExplorerOpening.Visibility = Visibility.Collapsed;
        ExplorerList.Children.Clear();
    }

    private void RenderExplorer(Position position, ExplorerSource source, ExplorerResult result)
    {
        ExplorerOpening.Visibility = result.Opening is null ? Visibility.Collapsed : Visibility.Visible;
        if (result.Opening is ExplorerOpening opening)
        {
            ExplorerEco.Text = opening.Eco;
            ExplorerOpeningName.Text = opening.Name;
        }

        ExplorerList.Children.Clear();
        if (result.MoveList.Count == 0)
        {
            ExplorerList.Children.Add(new TextBlock
            {
                Text = $"No {(source == ExplorerSource.Masters ? "master" : "Lichess")} games reached this position.",
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        var header = MoveRowGrid();
        header.Opacity = 0.55;
        header.Children.Add(Cell(new TextBlock { Text = "Move", FontSize = 12 }, 0));
        header.Children.Add(Cell(new TextBlock { Text = "Games", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right }, 1));
        header.Children.Add(Cell(new TextBlock { Text = "White · Draw · Black", FontSize = 12 }, 3));
        ExplorerList.Children.Add(new Border { Padding = new Thickness(6, 0, 6, 2), Child = header });

        foreach (var m in result.MoveList)
        {
            var move = position.ParseSan(m.San) ?? position.ParseUci(m.Uci);
            if (move is not Move legal) continue;
            ExplorerList.Children.Add(MoveRow(m, result.Total, legal));
        }

        if (result.GameList.Count > 0)
        {
            ExplorerList.Children.Add(new TextBlock
            {
                Text = "Top games",
                FontWeight = FontWeights.SemiBold,
                Opacity = 0.65,
                Margin = new Thickness(6, 10, 0, 2),
            });
            foreach (var g in result.GameList) ExplorerList.Children.Add(GameRow(source, g));
        }
    }

    private static Grid MoveRowGrid()
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return grid;
    }

    private Button MoveRow(ExplorerMove m, long total, Move move)
    {
        var grid = MoveRowGrid();
        grid.Children.Add(Cell(new TextBlock { Text = m.San, FontWeight = FontWeights.SemiBold }, 0));
        grid.Children.Add(Cell(new TextBlock { Text = Compact(m.Total), Opacity = 0.7, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }, 1));
        grid.Children.Add(Cell(new TextBlock
        {
            Text = total > 0 ? $"{Math.Round(100.0 * m.Total / total):0}%" : "",
            Opacity = 0.7,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        }, 2));
        grid.Children.Add(Cell(ResultBar(m), 3));

        var button = FlatRow(grid);
        string rating = m.AverageRating is int r ? $"Average rating {r}. " : "";
        var (w, d, b) = m.Percentages();
        ToolTipService.SetToolTip(button, $"{m.San}: {m.Total:N0} games. {rating}White won {w}%, {d}% drawn, Black won {b}%.\nClick to play it.");
        button.Click += (_, _) => OnMovePlayed(this, move);
        return button;
    }

    /// <summary>White wins, draws and Black wins as a stacked bar, Lichess style.</summary>
    private static Grid ResultBar(ExplorerMove m)
    {
        var (w, d, b) = m.Percentages();
        var bar = new Grid { Height = 18, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (share, brush, text) in new[] { (w, WhiteWins, Microsoft.UI.Colors.Black), (d, DrawBrush, Microsoft.UI.Colors.Black), (b, BlackWins, Microsoft.UI.Colors.White) })
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(share, 0.001), GridUnitType.Star) });
            var part = new Border { Background = brush };
            if (share >= 14)
                part.Child = new TextBlock
                {
                    Text = share + "%",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(text),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
            Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(part);
        }
        return bar;
    }

    private Button GameRow(ExplorerSource source, ExplorerGame g)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Cell(new TextBlock { Text = g.Result, FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 0));
        grid.Children.Add(Cell(new TextBlock
        {
            Text = $"{Player(g.White)} – {Player(g.Black)}",
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        }, 1));
        if (g.Year is int year)
            grid.Children.Add(Cell(new TextBlock { Text = year.ToString(CultureInfo.InvariantCulture), FontSize = 12, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center }, 2));
        var button = FlatRow(grid);
        ToolTipService.SetToolTip(button, "Open this game");
        button.Click += async (_, _) => await OpenExplorerGameAsync(source, g);
        return button;
    }

    private static string Player(ExplorerPlayer p) => (p.Name ?? "?") + (p.Rating is int r ? $" ({r})" : "");

    private async Task OpenExplorerGameAsync(ExplorerSource source, ExplorerGame g)
    {
        ExplorerBusy.IsActive = true;
        try
        {
            string pgn = await Client.ExplorerGamePgnAsync(source, g.Id);
            var game = Pgn.Parse(pgn);
            CancelReview();
            _review = null;
            _game = game;
            _ply = 0;
            TitleText.Text = $"{g.White.Name ?? "?"} vs {g.Black.Name ?? "?"}";
            Tabs.SelectedIndex = 0;
            ShowTab();
            Refresh(animate: false);
            Show($"Opened {TitleText.Text}{(g.Year is int y ? $" ({y})" : "")}. Use the arrow keys to step through it.", InfoBarSeverity.Success);
        }
        catch (LichessException ex)
        {
            Show("Couldn't open the game: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
        {
            Show("Couldn't read the game: " + ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            ExplorerBusy.IsActive = false;
        }
    }

    private static Button FlatRow(UIElement content) => new()
    {
        Content = content,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Padding = new Thickness(6, 3, 6, 3),
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        BorderThickness = new Thickness(0),
    };

    private static T Cell<T>(T element, int column) where T : FrameworkElement
    {
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>1234 → "1.2k", 2500000 → "2.5M".</summary>
    internal static string Compact(long n) => n switch
    {
        >= 1_000_000 => (n / 1_000_000.0).ToString(n >= 10_000_000 ? "0" : "0.#", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (n / 1_000.0).ToString(n >= 10_000 ? "0" : "0.#", CultureInfo.InvariantCulture) + "k",
        _ => n.ToString(CultureInfo.InvariantCulture),
    };
}
