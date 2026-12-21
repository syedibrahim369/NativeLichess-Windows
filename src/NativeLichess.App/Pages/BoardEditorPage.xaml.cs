using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>What the board editor starts from.</summary>
public sealed record BoardEditorRequest(string Fen, ChessColor Orientation);

/// <summary>
/// Sets up any position by placing pieces, with the side to move and castling rights, then analyses
/// it or plays it against Stockfish.
/// </summary>
public sealed partial class BoardEditorPage : Page
{
    private static readonly PieceType[] PaletteTypes = [PieceType.King, PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight, PieceType.Pawn];

    private PositionSetup _setup = PositionSetup.Start();
    private ChessColor _orientation = ChessColor.White;
    private Piece _tool = new(PieceType.Pawn, ChessColor.White);   // Piece.Empty is the eraser
    private readonly Border[] _cells = new Border[64];
    private readonly List<(Button Button, Piece Piece)> _paletteButtons = [];
    private bool? _painting;    // while the mouse is down: true places, false removes
    private int _lastPainted = -1;
    private double _square = 60;

    public BoardEditorPage()
    {
        InitializeComponent();
        SidePicker.Items = ["White", "Black"];
        SidePicker.SelectionChanged += (_, i) =>
        {
            _setup.SideToMove = i == 1 ? ChessColor.Black : ChessColor.White;
            Changed(updateFenBox: true);
        };
        BuildBoard();
        EditorBoard.PointerPressed += OnBoardPointerPressed;
        EditorBoard.PointerMoved += OnBoardPointerMoved;
        EditorBoard.PointerReleased += (_, _) => StopPainting();
        EditorBoard.PointerCaptureLost += (_, _) => StopPainting();
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is BoardEditorRequest request)
        {
            try { _setup = PositionSetup.FromFen(request.Fen); }
            catch (FenException) { _setup = PositionSetup.Start(); }
            _orientation = request.Orientation;
        }
        BuildPalettes();
        LoadControls();
        Render();
    }

    // ------------------------------------------------------------------ board

    private void BuildBoard()
    {
        for (int i = 0; i < 8; i++)
        {
            EditorBoard.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            EditorBoard.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (int cell = 0; cell < 64; cell++)
        {
            var border = new Border();
            Grid.SetRow(border, cell / 8);
            Grid.SetColumn(border, cell % 8);
            _cells[cell] = border;
            EditorBoard.Children.Add(border);
        }
    }

    /// <summary>The square shown in a cell (row 0 is the top of the board).</summary>
    private int SquareAt(int row, int column) => _orientation == ChessColor.White
        ? Squares.Make(column, 7 - row)
        : Squares.Make(7 - column, row);

    private void Render()
    {
        var theme = BoardTheme.Find(AppSettings.Current.BoardTheme);
        var set = PieceSet.Find(AppSettings.Current.PieceSet);
        for (int cell = 0; cell < 64; cell++)
        {
            int row = cell / 8, column = cell % 8;
            int square = SquareAt(row, column);
            bool light = (Squares.File(square) + Squares.Rank(square)) % 2 == 1;
            var border = _cells[cell];
            border.Background = new SolidColorBrush(light ? theme.Light : theme.Dark);

            var content = new Grid();
            var piece = _setup[square];
            if (!piece.IsEmpty) content.Children.Add(PieceView(set, piece, _square));
            // Coordinates on the edge squares, like the main board.
            var faint = new SolidColorBrush(light ? theme.Dark : theme.Light);
            if (column == 0)
                content.Children.Add(new TextBlock { Text = (Squares.Rank(square) + 1).ToString(), FontSize = Math.Max(9, _square * 0.16), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = faint, Margin = new Thickness(3, 1, 0, 0), IsHitTestVisible = false });
            if (row == 7)
                content.Children.Add(new TextBlock { Text = ((char)('a' + Squares.File(square))).ToString(), FontSize = Math.Max(9, _square * 0.16), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = faint, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 3, 1), IsHitTestVisible = false });
            border.Child = content;
        }
    }

    private static FrameworkElement PieceView(PieceSet set, Piece piece, double size)
    {
        if (set.Image(piece) is ImageSource image)
            return new Image { Source = image, Width = size * 0.9, Height = size * 0.9, IsHitTestVisible = false };
        return new TextBlock
        {
            Text = Symbol(piece),
            FontSize = size * 0.7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(piece.Color == ChessColor.White ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black),
            IsHitTestVisible = false,
        };
    }

    private static string Symbol(Piece piece)
    {
        const string white = "♔♕♖♗♘♙", black = "♚♛♜♝♞♟";
        int i = Array.IndexOf(PaletteTypes, piece.Type);
        return i < 0 ? "" : (piece.Color == ChessColor.White ? white : black)[i].ToString();
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBoard();

    private void LayoutBoard()
    {
        double paletteSpace = 2 * (PaletteSize() + 8);
        double size = Math.Max(200, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight - paletteSpace) / 8) * 8);
        EditorBoard.Width = size;
        EditorBoard.Height = size;
        double square = size / 8;
        if (Math.Abs(square - _square) > 0.5)
        {
            _square = square;
            Render();
            BuildPalettes();
        }
    }

    private double PaletteSize() => Math.Clamp(_square * 0.8, 36, 56);

    // ------------------------------------------------------------------ painting

    private int? SquareFromPoint(Windows.Foundation.Point p)
    {
        if (EditorBoard.ActualWidth <= 0) return null;
        double cell = EditorBoard.ActualWidth / 8;
        int column = (int)Math.Floor(p.X / cell), row = (int)Math.Floor(p.Y / cell);
        if ((uint)column > 7 || (uint)row > 7) return null;
        return SquareAt(row, column);
    }

    private void OnBoardPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(EditorBoard);
        if (SquareFromPoint(point.Position) is not int square) return;
        bool right = point.Properties.IsRightButtonPressed;
        // Clicking a square that already holds the chosen piece removes it.
        bool place = !right && !_tool.IsEmpty && _setup[square] != _tool;
        _painting = place;
        _lastPainted = -1;
        EditorBoard.CapturePointer(e.Pointer);
        Paint(square);
        e.Handled = true;
    }

    private void OnBoardPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_painting is null) return;
        if (SquareFromPoint(e.GetCurrentPoint(EditorBoard).Position) is int square) Paint(square);
    }

    private void Paint(int square)
    {
        if (square == _lastPainted || _painting is not bool place) return;
        _lastPainted = square;
        var piece = place ? _tool : Piece.Empty;
        // Pawns can't go on the first or last rank; skip those squares while painting.
        if (piece.Type == PieceType.Pawn && Squares.Rank(square) is 0 or 7) return;
        if (_setup[square] == piece) return;
        _setup[square] = piece;
        Changed(updateFenBox: true);
    }

    private void StopPainting()
    {
        _painting = null;
        _lastPainted = -1;
    }

    private void OnBoardContextRequested(UIElement sender, ContextRequestedEventArgs args) => args.Handled = true;

    // ------------------------------------------------------------------ palette

    private void BuildPalettes()
    {
        _paletteButtons.Clear();
        var set = PieceSet.Find(AppSettings.Current.PieceSet);
        // The side at the bottom of the board gets the palette below it.
        var bottom = _orientation;
        FillPalette(BottomPalette, set, bottom, withEraser: true);
        FillPalette(TopPalette, set, bottom.Opposite(), withEraser: false);
        UpdatePaletteSelection();
    }

    private void FillPalette(StackPanel panel, PieceSet set, ChessColor color, bool withEraser)
    {
        panel.Children.Clear();
        double size = PaletteSize();
        foreach (var type in PaletteTypes)
        {
            var piece = new Piece(type, color);
            var button = new Button
            {
                Width = size,
                Height = size,
                Padding = new Thickness(2),
                Content = PieceView(set, piece, size * 0.95),
            };
            ToolTipService.SetToolTip(button, $"{(color == ChessColor.White ? "White" : "Black")} {type.ToString().ToLowerInvariant()}");
            button.Click += (_, _) => { _tool = piece; UpdatePaletteSelection(); };
            _paletteButtons.Add((button, piece));
            panel.Children.Add(button);
        }
        if (withEraser)
        {
            var eraser = new Button { Width = size, Height = size, Content = new FontIcon { Glyph = "\uE75C", FontSize = size * 0.4 } };
            ToolTipService.SetToolTip(eraser, "Eraser: click squares to empty them");
            eraser.Click += (_, _) => { _tool = Piece.Empty; UpdatePaletteSelection(); };
            _paletteButtons.Add((eraser, Piece.Empty));
            panel.Children.Add(eraser);
        }
    }

    private void UpdatePaletteSelection()
    {
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        foreach (var (button, piece) in _paletteButtons)
        {
            bool selected = piece == _tool;
            button.BorderBrush = selected ? accent : null;
            button.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }

    // ------------------------------------------------------------------ side panel

    private void LoadControls()
    {
        SidePicker.SelectedIndex = _setup.SideToMove == ChessColor.Black ? 1 : 0;
        WhiteOO.IsChecked = _setup.WhiteKingside;
        WhiteOOO.IsChecked = _setup.WhiteQueenside;
        BlackOO.IsChecked = _setup.BlackKingside;
        BlackOOO.IsChecked = _setup.BlackQueenside;
        Changed(updateFenBox: true);
    }

    private void OnCastlingChanged(object sender, RoutedEventArgs e)
    {
        _setup.WhiteKingside = WhiteOO.IsChecked == true;
        _setup.WhiteQueenside = WhiteOOO.IsChecked == true;
        _setup.BlackKingside = BlackOO.IsChecked == true;
        _setup.BlackQueenside = BlackOOO.IsChecked == true;
        Changed(updateFenBox: true);
    }

    /// <summary>After any change: redraw, refresh the castling boxes, the FEN and the problem note.</summary>
    private void Changed(bool updateFenBox)
    {
        Render();
        WhiteOO.IsEnabled = _setup.CanCastle(ChessColor.White, true);
        WhiteOOO.IsEnabled = _setup.CanCastle(ChessColor.White, false);
        BlackOO.IsEnabled = _setup.CanCastle(ChessColor.Black, true);
        BlackOOO.IsEnabled = _setup.CanCastle(ChessColor.Black, false);
        if (updateFenBox) FenBox.Text = _setup.ToFen();

        string? problem = _setup.Problem();
        var position = problem is null ? _setup.ToPosition() : null;
        if (problem is null && position is not null && position.LegalMoves.Count == 0)
            problem = position.IsCheck ? "It's checkmate in this position." : "It's stalemate in this position.";
        ProblemBar.Message = problem ?? "";
        ProblemBar.IsOpen = problem is not null;
        bool legal = _setup.Problem() is null;
        AnalyseButton.IsEnabled = legal;
        PlayButton.IsEnabled = legal && position?.LegalMoves.Count > 0 && OfflinePlay.EngineAvailable && !PlayService.Current.EngineLocked;
        PlayText.Text = $"Play it as {(_setup.SideToMove == ChessColor.White ? "White" : "Black")} against Stockfish";
        ToolTipService.SetToolTip(PlayButton, OfflinePlay.EngineAvailable
            ? $"You play the side to move, at level {PlayService.Current.AiLevel} (change the level in Play)."
            : "Stockfish isn't installed.");
    }

    private void ApplyFen()
    {
        string text = FenBox.Text.Trim();
        if (text.Length == 0 || text == _setup.ToFen()) return;
        try
        {
            _setup = PositionSetup.FromFen(text);
            LoadControls();
        }
        catch (FenException ex)
        {
            ProblemBar.Message = "That FEN can't be read: " + ex.Message;
            ProblemBar.IsOpen = true;
        }
    }

    private void OnFenKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        ApplyFen();
    }

    private void OnFenLostFocus(object sender, RoutedEventArgs e) => ApplyFen();

    private void OnCopyFen(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(_setup.ToFen());
        Clipboard.SetContent(package);
    }

    private async void OnPasteFen(object sender, RoutedEventArgs e)
    {
        var content = Clipboard.GetContent();
        if (!content.Contains(StandardDataFormats.Text)) return;
        FenBox.Text = (await content.GetTextAsync()).Trim();
        ApplyFen();
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        _setup = PositionSetup.Start();
        LoadControls();
    }

    private void OnRandom960(object sender, RoutedEventArgs e)
    {
        int number = Random.Shared.Next(960);
        _setup = PositionSetup.Chess960Start(number);
        LoadControls();
        ToolTipService.SetToolTip((FrameworkElement)sender, $"A random Chess960 starting position (this one is number {number})");
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _setup.Clear();
        _setup.WhiteKingside = _setup.WhiteQueenside = _setup.BlackKingside = _setup.BlackQueenside = false;
        LoadControls();
    }

    private void Flip()
    {
        _orientation = _orientation.Opposite();
        BuildPalettes();
        Render();
    }

    private void OnFlip(object sender, RoutedEventArgs e) => Flip();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        if (e.Key == VirtualKey.F)
        {
            Flip();
            e.Handled = true;
        }
    }

    private void OnAnalyse(object sender, RoutedEventArgs e)
    {
        if (_setup.ToPosition() is not Position position) return;
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(new Game(position), _orientation, "Analysis board", AtEnd: true));
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (_setup.ToPosition() is not Position position || position.LegalMoves.Count == 0) return;
        OfflinePlay.Start(new OfflineGame(position, position.SideToMove, PlayService.Current.AiLevel));
        App.MainWindow?.OpenOfflineGame();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => App.MainWindow?.ShowAnalysis();
}
