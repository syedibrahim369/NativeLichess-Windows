using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Controls;

/// <summary>
/// A player's name, title and rating above or below the board, the pieces they have captured and how far
/// ahead on material they are, with their clock on the right.
/// </summary>
public sealed class PlayerBar : UserControl
{
    private static readonly SolidColorBrush TitleBrush = new(BoardTheme.Hex(0xE69F00));
    private static readonly SolidColorBrush ActiveClock = new(BoardTheme.Hex(0x3D6E2F));
    private static readonly SolidColorBrush LowClock = new(BoardTheme.Hex(0xA23A2E));
    private static readonly SolidColorBrush OnClock = new(Microsoft.UI.Colors.White);
    private static readonly SolidColorBrush IdleClock = new(BoardTheme.Hex(0x808080, 0.18));

    private readonly Border _swatch = new() { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.Bold, Foreground = TitleBrush, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _name = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _rating = new() { Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _captured = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 };
    private readonly TextBlock _lead = new() { Opacity = 0.65, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private string _materialKey = "";
    private readonly TextBlock _clock = new() { FontSize = 22, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), FontWeight = FontWeights.SemiBold };
    private readonly Border _clockBox;

    public PlayerBar()
    {
        var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(_swatch);
        who.Children.Add(_title);
        who.Children.Add(_name);
        who.Children.Add(_rating);
        who.Children.Add(_captured);
        who.Children.Add(_lead);

        _clockBox = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 0, 14, 1),
            MinWidth = 96,
            Height = 36,
            VerticalAlignment = VerticalAlignment.Center,
            Background = IdleClock,
            Child = _clock,
            Visibility = Visibility.Collapsed,
        };
        _clock.HorizontalAlignment = HorizontalAlignment.Center;
        _clock.VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_clock, FontNumeralAlignment.Tabular); // digits don't jump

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

    /// <summary>
    /// Shows the pieces <paramref name="color"/> has captured in <paramref name="position"/>, as small grey
    /// icons, and "+N" when they are ahead on material. Hidden when turned off in Settings (or with no position).
    /// </summary>
    public void SetMaterial(Position? position, ChessColor color)
    {
        if (position is null || !AppSettings.Current.ShowMaterial)
        {
            _materialKey = "";
            _captured.Children.Clear();
            _lead.Text = "";
            return;
        }
        var material = Material.Of(position);
        var captured = material.CapturedBy(color);
        int lead = material.Lead(color);
        string key = $"{AppSettings.Current.PieceSet}|{string.Join(",", captured)}|{lead}";
        if (key == _materialKey) return; // nothing changed: keep the icons
        _materialKey = key;

        // One group per kind of piece, slightly overlapping, like a small pile. Always the light pieces:
        // black ones can't be seen on a dark window, and whose they are is clear from the player.
        _captured.Children.Clear();
        const double size = 18;
        foreach (var group in captured.GroupBy(type => type))
        {
            var pile = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var type in group)
            {
                var icon = ChessBoard.CreatePieceVisual(new Piece(type, ChessColor.White), size);
                if (pile.Children.Count > 0) icon.Margin = new Thickness(-size * 0.45, 0, 0, 0);
                pile.Children.Add(icon);
            }
            _captured.Children.Add(pile);
        }
        _lead.Text = lead > 0 ? $"+{lead}" : "";
        ToolTipService.SetToolTip(_captured, captured.Count == 0 ? null : $"Captured: {string.Join(", ", captured.GroupBy(t => t).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}s" : g.Key.ToString().ToLowerInvariant()))}");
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
        if (running) _clock.Foreground = OnClock; // readable on green and red in the light theme too
        else _clock.ClearValue(TextBlock.ForegroundProperty);
        _clock.Opacity = running ? 1 : 0.75;
    }
}
