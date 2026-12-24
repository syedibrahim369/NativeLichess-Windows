using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Documents;
using NativeLichess.Chess;
using NativeLichess.Lichess.Openings;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Controls;

/// <summary>
/// Numbered moves in two columns; the current one is highlighted and clicking a move jumps to it.
/// Above them, the name of the opening reached so far.
/// </summary>
public sealed class MoveListView : UserControl
{
    private readonly StackPanel _list = new() { Spacing = 0, Padding = new Thickness(0, 0, 0, 4) };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _opening = new()
    {
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(12, 9, 12, 9),
        Visibility = Visibility.Collapsed,
    };

    public MoveListView()
    {
        _scroller = new ScrollViewer { Content = _list };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(_opening);
        Grid.SetRow(_scroller, 1);
        layout.Children.Add(_scroller);
        Content = new Border
        {
            Style = (Style)Application.Current.Resources["Card"],
            Padding = new Thickness(0),
            Child = layout,
        };
    }

    /// <summary>Whether to name the opening above the moves.</summary>
    public bool ShowOpening { get; set; } = true;

    /// <summary>"C50 Italian Game: Giuoco Piano" for the position at <paramref name="ply"/>, or nothing.</summary>
    private void ShowOpeningName(Game game, int ply)
    {
        var opening = ShowOpening ? OpeningBook.ForGame(game, ply) : null;
        _opening.Visibility = opening is null ? Visibility.Collapsed : Visibility.Visible;
        if (opening is null) return;
        _opening.Inlines.Clear();
        _opening.Inlines.Add(new Run { Text = opening.Eco + "  ", Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] });
        _opening.Inlines.Add(new Run { Text = opening.Family, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (opening.Variation is string variation) _opening.Inlines.Add(new Run { Text = ": " + variation });
        ToolTipService.SetToolTip(_opening, $"{opening.Name} ({opening.Eco})");
    }

    /// <summary>The user clicked the move that leads to this ply.</summary>
    public event EventHandler<int>? PlySelected;

    private static readonly SolidColorBrush NumberColumn = new(Windows.UI.Color.FromArgb(0x16, 0x80, 0x80, 0x80));

    public string EmptyText { get; set; } = "Make a move on the board.";

    /// <summary>Game review: a symbol shown after a move (by move index), such as "??" in red.</summary>
    public Func<int, (string Symbol, Windows.UI.Color Color)?>? Annotation { get; set; }

    public void Show(Game game, int currentPly)
    {
        ShowOpeningName(game, currentPly);
        _list.Children.Clear();
        if (game.PlyCount == 0)
        {
            _list.Children.Add(new TextBlock { Text = EmptyText, Opacity = 0.6, Margin = new Thickness(14, 12, 14, 12), TextWrapping = TextWrapping.Wrap });
            return;
        }

        int moveNumber = game.StartPosition.FullmoveNumber;
        int i = 0;
        Button? current = null;
        while (i < game.PlyCount)
        {
            var row = new Grid { ColumnSpacing = 2, Padding = new Thickness(0, 0, 4, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // The numbers sit on their own tinted column, as on lichess.org.
            row.Children.Add(new Border
            {
                Background = NumberColumn,
                Child = new TextBlock { Text = $"{moveNumber}", Opacity = 0.55, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });

            bool whiteToMove = game.Positions[i].SideToMove == ChessColor.White;
            if (!whiteToMove)
            {
                var dots = new TextBlock { Text = "…", Opacity = 0.4, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(dots, 1);
                row.Children.Add(dots);
            }
            for (int col = whiteToMove ? 1 : 2; col <= 2 && i < game.PlyCount; col++, i++)
            {
                var button = MoveButton(game.SanMoves[i], i + 1, i + 1 == currentPly, Annotation?.Invoke(i));
                Grid.SetColumn(button, col);
                row.Children.Add(button);
                if (i + 1 == currentPly) current = button;
            }
            _list.Children.Add(row);
            moveNumber++;
        }

        if (current is not null) current.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
        else if (currentPly >= game.PlyCount) _scroller.ChangeView(null, double.MaxValue, null, disableAnimation: true);
    }

    private Button MoveButton(string san, int ply, bool isCurrent, (string Symbol, Windows.UI.Color Color)? annotation)
    {
        object content = san;
        if (annotation is var (symbol, color))
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            panel.Children.Add(new TextBlock { Text = san });
            panel.Children.Add(new TextBlock
            {
                Text = symbol,
                FontWeight = Microsoft.UI.Text.FontWeights.Black,
                Foreground = new SolidColorBrush(color),
            });
            content = panel;
        }
        var button = new Button
        {
            Content = content,
            Style = (Style)Application.Current.Resources["MoveButton"],
        };
        if (isCurrent)
        {
            var accent = (Windows.UI.Color)Application.Current.Resources["SystemAccentColor"];
            button.Background = new SolidColorBrush(accent) { Opacity = 0.35 };
            button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        }
        button.Click += (_, _) => PlySelected?.Invoke(this, ply);
        return button;
    }
}
