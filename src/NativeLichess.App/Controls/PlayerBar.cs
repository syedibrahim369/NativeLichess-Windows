using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeLichess.Board;
using NativeLichess.Lichess.Models;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Controls;

/// <summary>A player's name, title and rating above or below the board, with their clock on the right.</summary>
public sealed class PlayerBar : UserControl
{
    private static readonly SolidColorBrush TitleBrush = new(BoardTheme.Hex(0xE69F00));
    private static readonly SolidColorBrush ActiveClock = new(BoardTheme.Hex(0x3D6E2F));
    private static readonly SolidColorBrush LowClock = new(BoardTheme.Hex(0xA23A2E));
    private static readonly SolidColorBrush IdleClock = new(BoardTheme.Hex(0x808080, 0.18));

    private readonly Border _swatch = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.Bold, Foreground = TitleBrush, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _rating = new() { Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _clock = new() { FontSize = 24, FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.SemiBold };
    private readonly Border _clockBox;

    public PlayerBar()
    {
        var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(_swatch);
        who.Children.Add(_title);
        who.Children.Add(_name);
        who.Children.Add(_rating);

        _clockBox = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 2, 14, 4),
            MinWidth = 110,
            Background = IdleClock,
            Child = _clock,
            Visibility = Visibility.Collapsed,
        };
        _clock.HorizontalAlignment = HorizontalAlignment.Right;

        var grid = new Grid { Height = 44, ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(who);
        Grid.SetColumn(_clockBox, 1);
        grid.Children.Add(_clockBox);
        Content = grid;
    }

    public void SetPlayer(BoardPlayer? player, ChessColor color)
    {
        _swatch.Background = new SolidColorBrush(color == ChessColor.White ? BoardTheme.Hex(0xF2F2F2) : BoardTheme.Hex(0x262421));
        _swatch.BorderBrush = new SolidColorBrush(BoardTheme.Hex(0x808080));
        _title.Text = player?.Title ?? "";
        _title.Visibility = string.IsNullOrEmpty(player?.Title) ? Visibility.Collapsed : Visibility.Visible;
        _name.Text = player?.DisplayName ?? "…";
        _rating.Text = player?.Rating is int r ? (player.Provisional == true ? $"{r}?" : r.ToString()) : "";
    }

    /// <summary>Shows the clock (null hides it). The running clock is green, and red under 20 seconds.</summary>
    public void SetClock(double? seconds, bool running)
    {
        if (seconds is not double s)
        {
            _clockBox.Visibility = Visibility.Collapsed;
            return;
        }
        _clockBox.Visibility = Visibility.Visible;
        _clock.Text = Lichess.Play.LiveGameState.FormatClock(s);
        _clockBox.Background = running ? (s < 20 ? LowClock : ActiveClock) : IdleClock;
        _clock.Opacity = running ? 1 : 0.75;
    }
}
