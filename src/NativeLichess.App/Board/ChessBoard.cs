using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Chess;
using NativeLichess.Services;
using Windows.Foundation;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;
using UiColor = Windows.UI.Color;

namespace NativeLichess.Board;

public enum ShapeBrush
{
    Green,
    Red,
    Blue,
    Yellow,
}

/// <summary>A user-drawn annotation: an arrow, or a circle when From == To.</summary>
public readonly record struct BoardShape(int From, int To, ShapeBrush Brush);

/// <summary>A badge in the corner of a square (game review: ??, ?, ?!, ✓).</summary>
public readonly record struct SquareBadge(int Square, string Symbol, UiColor Color);

/// <summary>A premove as the user entered it; it is checked for legality once it is our turn.</summary>
public readonly record struct PremoveRequest(int From, int To, PieceType Promotion = PieceType.None);

/// <summary>
/// The interactive chessboard: drag-and-drop or click-to-click moves, sliding pieces, legal-move dots,
/// last-move/check highlights, promotion picker, premoves, and right-click arrows and circles.
/// Everything is laid out in an 800×800 canvas inside a Viewbox, so it scales to any size.
/// </summary>
public sealed partial class ChessBoard : UserControl
{
    private const double S = 100;
    private const double BoardSize = 8 * S;
    private const double DragThreshold = 4;
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(170);
    private static readonly FontFamily PieceFont = new("Segoe UI Symbol");

    private static readonly UiColor LastMoveColor = BoardTheme.Hex(0x9BC700, 0.41);
    private static readonly UiColor PremoveColorHighlight = BoardTheme.Hex(0x141E55, 0.45);
    private static readonly UiColor SelectedColor = BoardTheme.Hex(0x14551E, 0.5);
    private static readonly UiColor HintColor = BoardTheme.Hex(0x3692E7, 0.55);
    private static readonly UiColor EngineArrowColor = BoardTheme.Hex(0x15781B);

    private readonly Canvas _root;
    private readonly Canvas _squareLayer = new();
    private readonly Canvas _highlightLayer = new();
    private readonly Canvas _coordLayer = new();
    private readonly Canvas _pieceLayer = new();
    private readonly Canvas _shapeLayer = new();
    private readonly Canvas _dragLayer = new();
    private readonly Canvas _overlayLayer = new();
    private readonly Rectangle[] _squares = new Rectangle[64];
    private readonly List<Sprite> _sprites = [];
    private readonly List<BoardShape> _shapes = [];

    private Position _position = Position.Initial;
    private Move? _lastMove;
    private ChessColor _orientation = ChessColor.White;
    private ChessColor? _movable;
    private ChessColor? _premoveColor;
    private PremoveRequest? _premove;
    private int? _hint;
    private IReadOnlyList<(int From, int To)> _engineArrows = [];
    private SquareBadge? _badge;

    private int _nextSpriteId;
    private int? _skipAnimationTo;
    private int? _selected;
    private int? _dragFrom;
    private Point? _dragPoint;
    private Point _pressPoint;
    private bool _dragWasSelected;
    private bool _gestureActive;
    private (int From, int To)? _promotion;
    private BoardShape? _drawing;
    private FrameworkElement? _dragVisual;

    public ChessBoard()
    {
        _root = new Canvas
        {
            Width = BoardSize,
            Height = BoardSize,
            Background = new SolidColorBrush(Colors.Transparent),
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, BoardSize, BoardSize) },
        };
        foreach (var layer in new[] { _squareLayer, _highlightLayer, _coordLayer, _pieceLayer, _shapeLayer, _dragLayer, _overlayLayer })
        {
            layer.IsHitTestVisible = false;
            _root.Children.Add(layer);
        }
        for (int sq = 0; sq < 64; sq++)
        {
            _squares[sq] = new Rectangle { Width = S, Height = S };
            _squareLayer.Children.Add(_squares[sq]);
        }

        // The grid's corner radius clips the squares, so the board has soft corners.
        var frame = new Grid { CornerRadius = new CornerRadius(6) };
        frame.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = _root });
        Content = frame;
        IsTabStop = true;
        UseSystemFocusVisuals = false;

        _root.PointerPressed += OnPointerPressed;
        _root.PointerMoved += OnPointerMoved;
        _root.PointerReleased += OnPointerReleased;
        _root.PointerCanceled += (_, _) => CancelGesture();
        _root.PointerCaptureLost += (_, _) => CancelGesture();
        _root.RightTapped += (_, e) => e.Handled = true;

        Loaded += (_, _) => AppSettings.Current.PropertyChanged += OnSettingsChanged;
        Unloaded += (_, _) => AppSettings.Current.PropertyChanged -= OnSettingsChanged;

        LayoutSquares();
        LayoutCoordinates();
        SyncSprites(null, _position, animate: false);
        RenderHighlights();
    }

    /// <summary>The user played a legal move on the board.</summary>
    public event EventHandler<Move>? MovePlayed;

    /// <summary>The user set (or cleared, with null) a premove.</summary>
    public event EventHandler<PremoveRequest?>? PremoveChanged;

    public Position Position => _position;

    public Move? LastMove => _lastMove;

    public ChessColor Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value) return;
            _orientation = value;
            LayoutSquares();
            LayoutCoordinates();
            foreach (var sprite in _sprites) PlaceSprite(sprite, animate: false);
            RenderHighlights();
            RenderShapes();
            RenderOverlay();
        }
    }

    /// <summary>The color the user may move, or null for a read-only board.</summary>
    public ChessColor? Movable
    {
        get => _movable;
        set
        {
            if (_movable == value) return;
            _movable = value;
            _selected = null;
            RenderHighlights();
        }
    }

    /// <summary>The color that may queue a premove while it is the opponent's turn (null = no premoves).</summary>
    public ChessColor? PremoveColor
    {
        get => _premoveColor;
        set { _premoveColor = value; RenderHighlights(); }
    }

    public PremoveRequest? Premove
    {
        get => _premove;
        set { _premove = value; RenderHighlights(); }
    }

    /// <summary>A square to highlight in blue (puzzle hints).</summary>
    public int? Hint
    {
        get => _hint;
        set { _hint = value; RenderHighlights(); }
    }

    /// <summary>Engine best-move arrows; the first is drawn strongest.</summary>
    public IReadOnlyList<(int From, int To)> EngineArrows
    {
        get => _engineArrows;
        set { _engineArrows = value ?? []; RenderShapes(); }
    }

    /// <summary>Game review: the better move, drawn as a green arrow.</summary>
    public (int From, int To)? BestMoveArrow
    {
        get => _bestMoveArrow;
        set { _bestMoveArrow = value; RenderShapes(); }
    }

    private (int From, int To)? _bestMoveArrow;

    public SquareBadge? Badge
    {
        get => _badge;
        set { _badge = value; RenderShapes(); }
    }

    /// <summary>Whether right-click arrows and circles can be drawn.</summary>
    public bool AllowShapes { get; set; } = true;

    public void Flip() => Orientation = _orientation.Opposite();

    public void ClearShapes()
    {
        _shapes.Clear();
        RenderShapes();
    }

    /// <summary>Shows a new position. Pieces slide when it follows from the old one by <paramref name="lastMove"/>.</summary>
    public void SetPosition(Position position, Move? lastMove = null, bool animate = true)
    {
        var old = _position;
        _position = position;
        _lastMove = lastMove;
        // A sound when the board moves on by one move (a move played or received, or stepping forward).
        if (lastMove is Move played && old.IsLegal(played) && old.Play(played).RepetitionKey == position.RepetitionKey)
            Services.Sounds.PlayMove(old, played);
        bool doAnimate = animate && AppSettings.Current.AnimateMoves;
        SyncSprites(old, position, doAnimate);
        _skipAnimationTo = null;
        _selected = null;
        _promotion = null;
        _shapes.Clear();
        CancelGesture();
        RenderHighlights();
        RenderShapes();
        RenderOverlay();
    }

    // ------------------------------------------------------------------ geometry

    private (int Col, int Row) Cell(int square) => _orientation == ChessColor.White
        ? (Squares.File(square), 7 - Squares.Rank(square))
        : (7 - Squares.File(square), Squares.Rank(square));

    private Point TopLeft(int square)
    {
        var (col, row) = Cell(square);
        return new Point(col * S, row * S);
    }

    private Point Center(int square)
    {
        var p = TopLeft(square);
        return new Point(p.X + S / 2, p.Y + S / 2);
    }

    private int? SquareAt(Point p)
    {
        int col = (int)Math.Floor(p.X / S), row = (int)Math.Floor(p.Y / S);
        if ((uint)col > 7 || (uint)row > 7) return null;
        int file = _orientation == ChessColor.White ? col : 7 - col;
        int rank = _orientation == ChessColor.White ? 7 - row : row;
        return Squares.Make(file, rank);
    }

    private static SolidColorBrush Brush(UiColor color) => new(color);

    // ------------------------------------------------------------------ board, coordinates

    private void LayoutSquares()
    {
        var theme = BoardTheme.Find(AppSettings.Current.BoardTheme);
        var light = Brush(theme.Light);
        var dark = Brush(theme.Dark);
        for (int sq = 0; sq < 64; sq++)
        {
            var p = TopLeft(sq);
            Canvas.SetLeft(_squares[sq], p.X);
            Canvas.SetTop(_squares[sq], p.Y);
            _squares[sq].Fill = Squares.IsLight(sq) ? light : dark;
        }
    }

    private void LayoutCoordinates()
    {
        _coordLayer.Children.Clear();
        if (!AppSettings.Current.ShowCoordinates) return;
        var theme = BoardTheme.Find(AppSettings.Current.BoardTheme);
        bool white = _orientation == ChessColor.White;
        for (int i = 0; i < 8; i++)
        {
            int file = white ? i : 7 - i;
            int bottom = Squares.Make(file, white ? 0 : 7);
            AddCoordinate(bottom, ((char)('a' + file)).ToString(), HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 5, 2), theme);

            int rank = white ? 7 - i : i;
            int left = Squares.Make(white ? 0 : 7, rank);
            AddCoordinate(left, (rank + 1).ToString(), HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(5, 2, 0, 0), theme);
        }
    }

    private void AddCoordinate(int square, string text, HorizontalAlignment h, VerticalAlignment v, Thickness margin, BoardTheme theme)
    {
        var cell = new Grid { Width = S, Height = S };
        cell.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = S * 0.2,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = Brush(Squares.IsLight(square) ? theme.Dark : theme.Light),
            HorizontalAlignment = h,
            VerticalAlignment = v,
            Margin = margin,
        });
        var p = TopLeft(square);
        Canvas.SetLeft(cell, p.X);
        Canvas.SetTop(cell, p.Y);
        _coordLayer.Children.Add(cell);
    }

    // ------------------------------------------------------------------ highlights and move dots

    private void RenderHighlights()
    {
        _highlightLayer.Children.Clear();

        if (_lastMove is Move last)
        {
            AddSquareFill(last.From, LastMoveColor);
            AddSquareFill(last.To, LastMoveColor);
        }
        if (_premove is PremoveRequest pm)
        {
            AddSquareFill(pm.From, PremoveColorHighlight);
            AddSquareFill(pm.To, PremoveColorHighlight);
        }
        int? active = _selected ?? _dragFrom;
        if (active is int sel) AddSquareFill(sel, SelectedColor);
        if (_hint is int hint) AddSquareFill(hint, HintColor);

        if (_position.IsCheck)
        {
            int king = _position.KingSquare(_position.SideToMove);
            var p = TopLeft(king);
            var glow = new Rectangle
            {
                Width = S,
                Height = S,
                Fill = new RadialGradientBrush
                {
                    Center = new Point(0.5, 0.5),
                    GradientOrigin = new Point(0.5, 0.5),
                    RadiusX = 0.62,
                    RadiusY = 0.62,
                    GradientStops =
                    {
                        new GradientStop { Color = BoardTheme.Hex(0xFF0000), Offset = 0 },
                        new GradientStop { Color = BoardTheme.Hex(0xE70000, 0.9), Offset = 0.25 },
                        new GradientStop { Color = BoardTheme.Hex(0xA90000, 0), Offset = 1 },
                    },
                },
            };
            Canvas.SetLeft(glow, p.X);
            Canvas.SetTop(glow, p.Y);
            _highlightLayer.Children.Add(glow);
        }

        if (active is int from && AppSettings.Current.ShowLegalMoves)
        {
            bool premove = CanPremove(from);
            var color = premove ? PremoveColorHighlight : SelectedColor;
            foreach (int to in Destinations(from))
            {
                var p = TopLeft(to);
                Shape dot = _position[to].IsEmpty
                    ? new Ellipse { Width = S * 0.26, Height = S * 0.26, Fill = Brush(color) }
                    : new Ellipse { Width = S * 0.9, Height = S * 0.9, Stroke = Brush(color), StrokeThickness = S * 0.08 };
                Canvas.SetLeft(dot, p.X + (S - dot.Width) / 2);
                Canvas.SetTop(dot, p.Y + (S - dot.Height) / 2);
                _highlightLayer.Children.Add(dot);
            }
        }
    }

    private void AddSquareFill(int square, UiColor color)
    {
        var p = TopLeft(square);
        var rect = new Rectangle { Width = S, Height = S, Fill = Brush(color) };
        Canvas.SetLeft(rect, p.X);
        Canvas.SetTop(rect, p.Y);
        _highlightLayer.Children.Add(rect);
    }

    // ------------------------------------------------------------------ pieces

    private sealed class Sprite(int id, Piece piece, int square, Grid visual)
    {
        public int Id { get; } = id;
        public Piece Piece { get; set; } = piece;
        public int Square { get; set; } = square;
        public Grid Visual { get; } = visual;
        public TranslateTransform Transform { get; } = new();
        public Storyboard? Animation { get; set; }
    }

    /// <summary>Draws a piece in the piece set chosen in Settings.</summary>
    internal static Grid CreatePieceVisual(Piece piece, double size, PieceSet? set = null)
    {
        var grid = new Grid { Width = size, Height = size, IsHitTestVisible = false };
        FillPieceVisual(grid, piece, size, set);
        return grid;
    }

    private static void FillPieceVisual(Grid grid, Piece piece, double size, PieceSet? set = null)
    {
        grid.Children.Clear();
        set ??= PieceSet.Find(AppSettings.Current.PieceSet);
        if (set.Image(piece) is ImageSource image)
        {
            grid.Children.Add(new Image { Source = image, Stretch = Stretch.Uniform, Width = size, Height = size });
            return;
        }
        FillSymbolVisual(grid, piece, size);
    }

    /// <summary>
    /// The "Symbols" set: the solid Unicode glyph in the piece color with the outline glyph on top,
    /// plus a soft shadow.
    /// </summary>
    private static void FillSymbolVisual(Grid grid, Piece piece, double size)
    {
        string solid = ((char)(0x265A + KingOffset(piece.Type))).ToString() + "︎";
        string outline = ((char)(0x2654 + KingOffset(piece.Type))).ToString() + "︎";
        bool white = piece.Color == ChessColor.White;
        var dark = BoardTheme.Hex(0x1F1F1F);

        grid.Children.Add(Glyph(solid, BoardTheme.Hex(0x000000, 0.35), size, offsetY: size * 0.02));
        grid.Children.Add(Glyph(solid, white ? Colors.White : dark, size));
        grid.Children.Add(Glyph(outline, white ? Colors.Black : dark, size));
    }

    private static int KingOffset(PieceType type) => type switch
    {
        PieceType.King => 0,
        PieceType.Queen => 1,
        PieceType.Rook => 2,
        PieceType.Bishop => 3,
        PieceType.Knight => 4,
        _ => 5,
    };

    private static TextBlock Glyph(string text, UiColor color, double size, double offsetY = 0) => new()
    {
        Text = text,
        FontFamily = PieceFont,
        FontSize = size * 1.08,
        Foreground = Brush(color),
        IsColorFontEnabled = false,
        TextLineBounds = TextLineBounds.Tight,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        RenderTransform = offsetY == 0 ? null : new TranslateTransform { Y = offsetY },
    };

    /// <summary>
    /// Keeps a stable sprite per piece so the moving piece (and the rook when castling) can slide.
    /// Anything else (jumps, takebacks, new games) is reconciled without animation.
    /// </summary>
    private void SyncSprites(Position? old, Position next, bool animate)
    {
        var bySquare = new Dictionary<int, Sprite>();
        foreach (var s in _sprites) bySquare[s.Square] = s;
        var moved = new HashSet<Sprite>();

        if (old is not null && _lastMove is Move m && old.IsLegal(m) && old.Play(m).BoardFen() == next.BoardFen()
            && bySquare.Remove(m.From, out var mover))
        {
            Sprite? rook = null;
            if (m.Kind == MoveKind.EnPassant)
                bySquare.Remove(Squares.Make(Squares.File(m.To), Squares.Rank(m.From)));
            if (m.IsCastle && bySquare.Remove(m.RookFrom, out rook))
            {
                rook.Square = m.RookTo;
                moved.Add(rook);
            }
            if (rook is not null) bySquare[m.RookTo] = rook;
            mover.Square = m.To;
            bySquare[m.To] = mover;
            moved.Add(mover);
        }

        var keep = new List<Sprite>(32);
        for (int sq = 0; sq < 64; sq++)
        {
            var piece = next[sq];
            if (piece.IsEmpty) continue;
            if (bySquare.TryGetValue(sq, out var sprite))
            {
                if (sprite.Piece != piece)
                {
                    if (!moved.Contains(sprite)) sprite = NewSprite(piece, sq);
                    else
                    {
                        sprite.Piece = piece; // promotion: the pawn turns into the new piece
                        FillPieceVisual(sprite.Visual, piece, S);
                    }
                }
            }
            else
            {
                sprite = NewSprite(piece, sq);
            }
            keep.Add(sprite);
        }

        foreach (var s in _sprites)
            if (!keep.Contains(s)) _pieceLayer.Children.Remove(s.Visual);
        _sprites.Clear();
        _sprites.AddRange(keep);

        foreach (var s in _sprites)
            PlaceSprite(s, animate && moved.Contains(s) && s.Square != _skipAnimationTo);
    }

    private Sprite NewSprite(Piece piece, int square)
    {
        var sprite = new Sprite(++_nextSpriteId, piece, square, CreatePieceVisual(piece, S));
        sprite.Visual.RenderTransform = sprite.Transform;
        var p = TopLeft(square);
        sprite.Transform.X = p.X;
        sprite.Transform.Y = p.Y;
        _pieceLayer.Children.Add(sprite.Visual);
        return sprite;
    }

    private void PlaceSprite(Sprite sprite, bool animate)
    {
        var to = TopLeft(sprite.Square);
        sprite.Animation?.Stop();
        sprite.Animation = null;
        double fromX = sprite.Transform.X, fromY = sprite.Transform.Y;
        sprite.Transform.X = to.X;
        sprite.Transform.Y = to.Y;
        sprite.Visual.Opacity = 1;
        if (!animate || (fromX == to.X && fromY == to.Y)) return;

        var storyboard = new Storyboard();
        storyboard.Children.Add(Slide(sprite.Transform, "X", fromX, to.X));
        storyboard.Children.Add(Slide(sprite.Transform, "Y", fromY, to.Y));
        Canvas.SetZIndex(sprite.Visual, 1);
        storyboard.Completed += (_, _) => Canvas.SetZIndex(sprite.Visual, 0);
        sprite.Animation = storyboard;
        storyboard.Begin();
    }

    private static DoubleAnimation Slide(TranslateTransform target, string property, double from, double to)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = AnimationDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    // ------------------------------------------------------------------ arrows, circles, badge

    private void RenderShapes()
    {
        _shapeLayer.Children.Clear();

        for (int i = _engineArrows.Count - 1; i >= 0; i--)
        {
            var (from, to) = _engineArrows[i];
            var c = EngineArrowColor;
            AddArrow(from, to, UiColor.FromArgb((byte)(i == 0 ? 204 : 102), c.R, c.G, c.B), S * (i == 0 ? 0.16 : 0.12));
        }

        if (_bestMoveArrow is var (bestFrom, bestTo))
            AddArrow(bestFrom, bestTo, ShapeColor(ShapeBrush.Green, 0.8), S * 0.16);

        var all = new List<BoardShape>(_shapes);
        if (_drawing is BoardShape d) all.Add(d);
        foreach (var shape in all)
        {
            var color = ShapeColor(shape.Brush, shape == _drawing ? 0.5 : 0.8);
            if (shape.From == shape.To)
            {
                var p = TopLeft(shape.From);
                var ring = new Ellipse { Width = S * 0.88, Height = S * 0.88, Stroke = Brush(color), StrokeThickness = S * 0.07 };
                Canvas.SetLeft(ring, p.X + S * 0.06);
                Canvas.SetTop(ring, p.Y + S * 0.06);
                _shapeLayer.Children.Add(ring);
            }
            else
            {
                AddArrow(shape.From, shape.To, color, S * 0.16);
            }
        }

        if (_badge is SquareBadge badge)
        {
            var c = Center(badge.Square);
            double size = S * 0.36;
            var bubble = new Grid { Width = size, Height = size };
            bubble.Children.Add(new Ellipse { Fill = Brush(badge.Color), Stroke = Brush(BoardTheme.Hex(0xFFFFFF, 0.9)), StrokeThickness = 2 });
            bubble.Children.Add(new TextBlock
            {
                Text = badge.Symbol,
                FontSize = S * 0.2,
                FontWeight = Microsoft.UI.Text.FontWeights.Black,
                Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextLineBounds = TextLineBounds.Tight,
            });
            Canvas.SetLeft(bubble, c.X + S * 0.4 - size / 2);
            Canvas.SetTop(bubble, c.Y - S * 0.4 - size / 2);
            _shapeLayer.Children.Add(bubble);
        }
    }

    private static UiColor ShapeColor(ShapeBrush brush, double opacity) => brush switch
    {
        ShapeBrush.Red => BoardTheme.Hex(0x882020, opacity),
        ShapeBrush.Blue => BoardTheme.Hex(0x003088, opacity),
        ShapeBrush.Yellow => BoardTheme.Hex(0xE68F00, opacity),
        _ => BoardTheme.Hex(0x15781B, opacity),
    };

    private void AddArrow(int fromSquare, int toSquare, UiColor color, double width)
    {
        var a = Center(fromSquare);
        var b = Center(toSquare);
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len == 0) return;
        double ux = dx / len, uy = dy / len;
        double head = S * 0.4;
        var tip = new Point(b.X - ux * S * 0.1, b.Y - uy * S * 0.1);
        var basePoint = new Point(tip.X - ux * head, tip.Y - uy * head);
        var brush = Brush(color);

        _shapeLayer.Children.Add(new Line
        {
            X1 = a.X,
            Y1 = a.Y,
            X2 = basePoint.X,
            Y2 = basePoint.Y,
            Stroke = brush,
            StrokeThickness = width,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Flat,
        });
        _shapeLayer.Children.Add(new Polygon
        {
            Fill = brush,
            Points = new PointCollection
            {
                tip,
                new Point(basePoint.X - uy * head * 0.55, basePoint.Y + ux * head * 0.55),
                new Point(basePoint.X + uy * head * 0.55, basePoint.Y - ux * head * 0.55),
            },
        });
    }

    private void ToggleShape(BoardShape shape)
    {
        int i = _shapes.FindIndex(s => s.From == shape.From && s.To == shape.To);
        if (i >= 0)
        {
            var existing = _shapes[i];
            _shapes.RemoveAt(i);
            if (existing.Brush != shape.Brush) _shapes.Add(shape);
        }
        else
        {
            _shapes.Add(shape);
        }
    }

    // Shift = red, Alt (or Ctrl) = blue, both = yellow; like lichess.org (Shift/Option on the Mac).
    private static ShapeBrush BrushFor(VirtualKeyModifiers modifiers)
    {
        bool shift = modifiers.HasFlag(VirtualKeyModifiers.Shift);
        bool alt = modifiers.HasFlag(VirtualKeyModifiers.Menu) || modifiers.HasFlag(VirtualKeyModifiers.Control);
        return (shift, alt) switch
        {
            (true, true) => ShapeBrush.Yellow,
            (true, false) => ShapeBrush.Red,
            (false, true) => ShapeBrush.Blue,
            _ => ShapeBrush.Green,
        };
    }

    // ------------------------------------------------------------------ promotion picker

    private void RenderOverlay()
    {
        _overlayLayer.Children.Clear();
        if (_promotion is not (int from, int to)) return;

        _overlayLayer.Children.Add(new Rectangle { Width = BoardSize, Height = BoardSize, Fill = Brush(BoardTheme.Hex(0x000000, 0.4)) });
        var color = _position[from].Color;
        foreach (var (square, type) in PromotionChoices(to))
        {
            var p = TopLeft(square);
            var cell = new Grid { Width = S, Height = S };
            cell.Children.Add(new Ellipse { Fill = Brush(BoardTheme.Hex(0xEBEBEB)) });
            cell.Children.Add(CreatePieceVisual(new Piece(type, color), S * 0.9));
            Canvas.SetLeft(cell, p.X);
            Canvas.SetTop(cell, p.Y);
            _overlayLayer.Children.Add(cell);
        }
    }

    /// <summary>Queen, knight, rook, bishop stacked from the promotion square toward the middle.</summary>
    private IEnumerable<(int Square, PieceType Type)> PromotionChoices(int to)
    {
        PieceType[] order = [PieceType.Queen, PieceType.Knight, PieceType.Rook, PieceType.Bishop];
        int step = Squares.Rank(to) == 7 ? -1 : 1;
        for (int i = 0; i < order.Length; i++)
            yield return (Squares.Make(Squares.File(to), Squares.Rank(to) + step * i), order[i]);
    }

    // ------------------------------------------------------------------ input

    private bool CanMove(int square)
    {
        var piece = _position[square];
        return MovePlayed is not null && _movable is ChessColor c && !piece.IsEmpty
            && piece.Color == c && _position.SideToMove == c;
    }

    private bool CanPremove(int square)
    {
        var piece = _position[square];
        return PremoveChanged is not null && AppSettings.Current.Premoves && _premoveColor is ChessColor c
            && !piece.IsEmpty && piece.Color == c && _position.SideToMove != c;
    }

    private HashSet<int> Destinations(int from)
    {
        var result = new HashSet<int>();
        if (CanMove(from))
        {
            foreach (var m in _position.LegalMovesFrom(from))
            {
                if (m.To != m.From) result.Add(m.To);
                if (m.IsCastle && _position.IsChess960) result.Add(m.RookFrom);
            }
        }
        else if (CanPremove(from))
        {
            result.UnionWith(_position.PremoveDestinations(from));
        }
        return result;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_root);
        Focus(FocusState.Pointer);
        int? square = SquareAt(point.Position);
        e.Handled = true;

        if (_promotion is (int from, int to))
        {
            _promotion = null;
            foreach (var (sq, type) in PromotionChoices(to))
            {
                if (sq != square) continue;
                var move = _position.MovesBetween(from, to).Find(m => m.Promotion == type);
                RenderOverlay();
                Raise(move);
                return;
            }
            RenderOverlay();
            return;
        }

        if (point.Properties.IsRightButtonPressed)
        {
            if (!AllowShapes || square is not int sq) return;
            _selected = null;
            _drawing = new BoardShape(sq, sq, BrushFor(e.KeyModifiers));
            _root.CapturePointer(e.Pointer);
            RenderHighlights();
            RenderShapes();
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;

        _gestureActive = true;
        _pressPoint = point.Position;
        if (_shapes.Count > 0) ClearShapes();

        if (square is int s && (CanMove(s) || CanPremove(s)))
        {
            // Clicking the castling rook while the king is selected castles instead of selecting the rook.
            bool isTargetOfSelection = _selected is int current && current != s && Destinations(current).Contains(s);
            if (!isTargetOfSelection)
            {
                _dragFrom = s;
                _dragWasSelected = _selected == s;
                _selected = s;
            }
        }
        _root.CapturePointer(e.Pointer);
        RenderHighlights();
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_root).Position;
        if (_drawing is BoardShape d)
        {
            if (SquareAt(p) is int sq && sq != d.To)
            {
                _drawing = d with { To = sq };
                RenderShapes();
            }
            return;
        }
        if (!_gestureActive || _dragFrom is not int from) return;
        if (_dragPoint is null && Distance(p, _pressPoint) <= DragThreshold) return;
        _dragPoint = p;
        ShowDragVisual(from, p);
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_root).Position;
        HandleRelease(p);
        // Release only after handling: releasing raises PointerCaptureLost, which cancels any gesture still open.
        _root.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void HandleRelease(Point p)
    {
        if (_drawing is BoardShape d)
        {
            _drawing = null;
            ToggleShape(d);
            RenderShapes();
            return;
        }
        if (!_gestureActive) return;
        _gestureActive = false;

        int? target = SquareAt(p);
        int? from = _dragFrom;
        bool wasDrag = _dragPoint is not null;
        _dragFrom = null;
        _dragPoint = null;
        HideDragVisual();

        if (from is int f)
        {
            if (target is int t && t != f) TryMove(f, t, wasDrag);
            else if (_dragWasSelected && !wasDrag) _selected = null;
        }
        else if (_selected is int sel && target is int t && Destinations(sel).Contains(t))
        {
            TryMove(sel, t, dragged: false);
        }
        else
        {
            _selected = null;
            if (_premove is not null) PremoveChanged?.Invoke(this, null);
        }
        RenderHighlights();
    }

    private void CancelGesture()
    {
        bool hadDrag = _dragVisual is not null || _drawing is not null;
        _gestureActive = false;
        _dragFrom = null;
        _dragPoint = null;
        _drawing = null;
        HideDragVisual();
        if (hadDrag)
        {
            RenderHighlights();
            RenderShapes();
        }
    }

    private void TryMove(int from, int to, bool dragged)
    {
        _selected = null;
        if (CanPremove(from))
        {
            if (!_position.PremoveDestinations(from).Contains(to)) return;
            var piece = _position[from];
            int lastRank = piece.Color == ChessColor.White ? 7 : 0;
            var promo = piece.Type == PieceType.Pawn && Squares.Rank(to) == lastRank ? PieceType.Queen : PieceType.None;
            PremoveChanged?.Invoke(this, new PremoveRequest(from, to, promo));
            return;
        }

        var candidates = _position.MovesBetween(from, to);
        if (candidates.Count == 0) return;
        if (candidates.Count > 1)
        {
            if (AppSettings.Current.AutoQueen)
            {
                if (dragged) _skipAnimationTo = to;
                Raise(candidates.Find(m => m.Promotion == PieceType.Queen));
            }
            else
            {
                _promotion = (from, to);
                RenderOverlay();
            }
            return;
        }
        if (dragged) _skipAnimationTo = candidates[0].To;
        Raise(candidates[0]);
    }

    private void Raise(Move move) => MovePlayed?.Invoke(this, move);

    private void ShowDragVisual(int from, Point p)
    {
        if (_dragVisual is null)
        {
            _dragVisual = CreatePieceVisual(_position[from], S * 1.15);
            _dragLayer.Children.Add(_dragVisual);
            foreach (var s in _sprites)
                if (s.Square == from) s.Visual.Opacity = 0;
        }
        Canvas.SetLeft(_dragVisual, p.X - _dragVisual.Width / 2);
        Canvas.SetTop(_dragVisual, p.Y - _dragVisual.Height / 2);
    }

    private void HideDragVisual()
    {
        if (_dragVisual is null) return;
        _dragLayer.Children.Remove(_dragVisual);
        _dragVisual = null;
        foreach (var s in _sprites) s.Visual.Opacity = 1;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.BoardTheme):
                LayoutSquares();
                LayoutCoordinates();
                break;
            case nameof(AppSettings.ShowCoordinates):
                LayoutCoordinates();
                break;
            case nameof(AppSettings.PieceSet):
                foreach (var sprite in _sprites) FillPieceVisual(sprite.Visual, sprite.Piece, S);
                break;
            case nameof(AppSettings.ShowLegalMoves):
                RenderHighlights();
                break;
        }
    }
}
