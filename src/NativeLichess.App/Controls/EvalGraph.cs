using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using Windows.Foundation;
using UiColor = Windows.UI.Color;

namespace NativeLichess.Controls;

/// <summary>
/// The evaluation over a whole game: White's winning chances as a white area over a dark one, dots for
/// mistakes, and a line at the current move. Click or drag to jump to a move.
/// </summary>
public sealed class EvalGraph : UserControl
{
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(BoardTheme.Hex(0x3A3836)) };
    private IReadOnlyList<double?> _shares = [];
    private IReadOnlyList<(int Ply, UiColor Color)> _marks = [];
    private int _current;

    public EvalGraph()
    {
        Content = new Border { CornerRadius = new CornerRadius(6), Child = _canvas };
        SizeChanged += (_, _) => Render();
        _canvas.PointerPressed += (_, e) =>
        {
            _canvas.CapturePointer(e.Pointer);
            Pick(e.GetCurrentPoint(_canvas).Position);
        };
        _canvas.PointerMoved += (_, e) =>
        {
            if (e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed) Pick(e.GetCurrentPoint(_canvas).Position);
        };
        _canvas.PointerReleased += (_, e) => _canvas.ReleasePointerCapture(e.Pointer);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    /// <summary>The user picked this ply.</summary>
    public event EventHandler<int>? PlySelected;

    /// <param name="whiteShares">White's share (0–1) per ply; null where it isn't known yet.</param>
    /// <param name="marks">Dots on the line, at the position after a move.</param>
    public void Set(IReadOnlyList<double?> whiteShares, IReadOnlyList<(int Ply, UiColor Color)> marks, int current)
    {
        _shares = whiteShares;
        _marks = marks;
        _current = current;
        Render();
    }

    private double StepX => _shares.Count > 1 ? ActualWidth / (_shares.Count - 1) : ActualWidth;

    private void Pick(Point p)
    {
        if (_shares.Count == 0) return;
        int ply = (int)Math.Round(p.X / StepX);
        ply = Math.Clamp(ply, 0, _shares.Count - 1);
        if (ply != _current) PlySelected?.Invoke(this, ply);
    }

    private void Render()
    {
        _canvas.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        if (_shares.Count > 0)
        {
            var area = new Polygon { Fill = new SolidColorBrush(BoardTheme.Hex(0xEDEDED)) };
            area.Points.Add(new Point(0, h));
            for (int i = 0; i < _shares.Count; i++)
            {
                if (_shares[i] is not double s) break;
                area.Points.Add(new Point(i * StepX, h * (1 - s)));
            }
            area.Points.Add(new Point(area.Points[^1].X, h));
            if (area.Points.Count > 2) _canvas.Children.Add(area);
        }

        _canvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = h / 2, Y2 = h / 2, Stroke = new SolidColorBrush(BoardTheme.Hex(0x888888, 0.6)), StrokeThickness = 1 });

        if (_shares.Count > 0)
        {
            double x = Math.Clamp(_current, 0, _shares.Count - 1) * StepX;
            _canvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = h, Stroke = new SolidColorBrush(BoardTheme.Hex(0xD85000, 0.9)), StrokeThickness = 2 });
        }

        foreach (var (ply, color) in _marks)
        {
            if (ply >= _shares.Count || _shares[ply] is not double s) continue;
            var dot = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(color), Stroke = new SolidColorBrush(BoardTheme.Hex(0x222222)), StrokeThickness = 1 };
            Canvas.SetLeft(dot, ply * StepX - 3.5);
            Canvas.SetTop(dot, h * (1 - s) - 3.5);
            _canvas.Children.Add(dot);
        }
    }
}
