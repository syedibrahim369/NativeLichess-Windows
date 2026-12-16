using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NativeLichess.Chess;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// Free analysis: play moves for both sides, step through them, flip, import/export FEN and PGN.
/// Playing a different move in the middle of the line replaces the rest of the line.
/// </summary>
public sealed partial class AnalysisPage : Page
{
    private Game _game = new();
    private int _ply;

    public AnalysisPage()
    {
        InitializeComponent();
        Board.MovePlayed += OnMovePlayed;
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        Loaded += (_, _) => Board.Focus(FocusState.Programmatic);
        Refresh(animate: false);
    }

    private Position Current => _game.Positions[_ply];

    private Move? LastMove => _ply > 0 ? _game.Moves[_ply - 1] : null;

    /// <summary>The board is square: as large as the space left of the side panel allows.</summary>
    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(160, Math.Floor(Math.Min(e.NewSize.Width, e.NewSize.Height)));
        Board.Width = size;
        Board.Height = size;
    }

    private void OnMovePlayed(object? sender, Move move)
    {
        if (_ply < _game.PlyCount && _game.Moves[_ply] == move)
        {
            _ply++;
        }
        else
        {
            _game.TruncateTo(_ply);
            _game.Play(move);
            _ply = _game.PlyCount;
        }
        Refresh(animate: true);
    }

    private void GoTo(int ply)
    {
        ply = Math.Clamp(ply, 0, _game.PlyCount);
        if (ply == _ply) return;
        bool forwardOne = ply == _ply + 1;
        _ply = ply;
        Refresh(animate: forwardOne);
    }

    private void Refresh(bool animate)
    {
        var position = Current;
        Board.SetPosition(position, LastMove, animate);
        Board.Movable = position.SideToMove;
        StatusText.Text = StatusFor(position);
        RenderMoveList();
    }

    private string StatusFor(Position position)
    {
        if (position.IsCheckmate) return $"Checkmate. {(position.SideToMove == ChessColor.White ? "Black" : "White")} wins.";
        if (position.IsStalemate) return "Stalemate.";
        if (position.IsInsufficientMaterial) return "Draw by insufficient material.";
        string side = position.SideToMove == ChessColor.White ? "White" : "Black";
        return position.IsCheck ? $"{side} to move, in check." : $"{side} to move.";
    }

    private void RenderMoveList()
    {
        MoveList.Children.Clear();
        var start = _game.StartPosition;
        int moveNumber = start.FullmoveNumber;
        int i = 0;
        Button? currentButton = null;

        if (_game.PlyCount == 0)
        {
            MoveList.Children.Add(new TextBlock { Text = "Make a move on the board.", Opacity = 0.6, Margin = new Thickness(8) });
            return;
        }

        while (i < _game.PlyCount)
        {
            var row = new Grid { ColumnSpacing = 4 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = $"{moveNumber}.", Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });

            bool whiteToMove = _game.Positions[i].SideToMove == ChessColor.White;
            if (!whiteToMove)
            {
                var dots = new TextBlock { Text = "…", Opacity = 0.4, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(dots, 1);
                row.Children.Add(dots);
            }
            for (int col = whiteToMove ? 1 : 2; col <= 2 && i < _game.PlyCount; col++, i++)
            {
                var button = MoveButton(i);
                Grid.SetColumn(button, col);
                row.Children.Add(button);
                if (i + 1 == _ply) currentButton = button;
            }
            MoveList.Children.Add(row);
            moveNumber++;
        }

        currentButton?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
    }

    private Button MoveButton(int index)
    {
        int ply = index + 1;
        var button = new Button
        {
            Content = _game.SanMoves[index],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 3, 8, 3),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Semibold"),
        };
        if (ply == _ply) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        else
        {
            button.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            button.BorderThickness = new Thickness(0);
        }
        button.Click += (_, _) => GoTo(ply);
        return button;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(_ply - 1); break;
            case VirtualKey.Right: GoTo(_ply + 1); break;
            case VirtualKey.Home or VirtualKey.Up: GoTo(0); break;
            case VirtualKey.End or VirtualKey.Down: GoTo(_game.PlyCount); break;
            case VirtualKey.F: Board.Flip(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnNewBoard(object sender, RoutedEventArgs e)
    {
        _game = new Game();
        _ply = 0;
        Message.IsOpen = false;
        Refresh(animate: false);
    }

    private void OnFlip(object sender, RoutedEventArgs e) => Board.Flip();

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(0);

    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(_ply - 1);

    private void OnNext(object sender, RoutedEventArgs e) => GoTo(_ply + 1);

    private void OnLast(object sender, RoutedEventArgs e) => GoTo(_game.PlyCount);

    private void OnCopyFen(object sender, RoutedEventArgs e)
    {
        Copy(Current.ToFen());
        Show("FEN copied.", InfoBarSeverity.Success);
    }

    private void OnCopyPgn(object sender, RoutedEventArgs e)
    {
        Copy(_game.ToPgn());
        Show("PGN copied.", InfoBarSeverity.Success);
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        string fen = Current.ToFen().Replace(' ', '_');
        string color = Board.Orientation == ChessColor.White ? "white" : "black";
        await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/analysis/standard/{fen}?color={color}"));
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        string text = ImportBox.Text.Trim();
        if (text.Length == 0) return;
        try
        {
            Game game;
            if (!text.Contains('[') && !text.Contains('.') && Position.TryFromFen(text, out var position))
                game = new Game(position!);
            else
                game = Pgn.Parse(text);

            _game = game;
            _ply = game.PlyCount;
            Board.Orientation = ChessColor.White;
            ImportBox.Text = "";
            Show(game.PlyCount > 0 ? $"Imported {game.PlyCount} moves." : "Position imported.", InfoBarSeverity.Success);
            Refresh(animate: false);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
        {
            Show(ex.Message, InfoBarSeverity.Error);
        }
    }

    private static void Copy(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private void Show(string text, InfoBarSeverity severity)
    {
        Message.Message = text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }
}
