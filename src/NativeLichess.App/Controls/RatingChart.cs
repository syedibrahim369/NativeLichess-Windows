using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using Windows.Foundation;

namespace NativeLichess.Controls;

/// <summary>A player's rating over time: a line with a soft area under it. Hover to see a date and rating.</summary>
public sealed class RatingChart : UserControl
{
    private const double LeftAxis = 44, BottomAxis = 20;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Canvas _hover = new() { IsHitTestVisible = false };
    private IReadOnlyList<(DateTime Date, int Rating)> _points = [];

    public RatingChart()
    {
        var grid = new Grid();
        grid.Children.Add(_canvas);
        grid.Children.Add(_hover);
        Content = grid;
        SizeChanged += (_, _) => Render();
        _canvas.PointerMoved += (_, e) => ShowHover(e.GetCurrentPoint(_canvas).Position);
        _canvas.PointerExited += (_, _) => _hover.Children.Clear();
    }

    public void Set(IReadOnlyList<(DateTime Date, int Rating)> points)
    {
        _points = points;
        Render();
    }

    private static Brush Accent => (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];

    private static Brush Faint => new SolidColorBrush(BoardTheme.Hex(0x808080, 0.25));

    private (double Lo, double Hi, DateTime Start, DateTime End) Bounds()
    {
        int lo = _points.Min(p => p.Rating), hi = _points.Max(p => p.Rating);
        double pad = Math.Max(20, (hi - lo) * 0.1);
        var start = _points[0].Date;
        var end = _points[^1].Date;
        if (end <= start) end = start.AddDays(1);
        return (Math.Floor((lo - pad) / 10) * 10, Math.Ceiling((hi + pad) / 10) * 10, start, end);
    }

    private Point Map((DateTime Date, int Rating) p, (double Lo, double Hi, DateTime Start, DateTime End) b)
    {
        double w = ActualWidth - LeftAxis, h = ActualHeight - BottomAxis;
        double x = LeftAxis + w * (p.Date - b.Start).TotalSeconds / (b.End - b.Start).TotalSeconds;
        double y = h * (1 - (p.Rating - b.Lo) / (b.Hi - b.Lo));
        return new Point(x, y);
    }

    private void Render()
    {
        _canvas.Children.Clear();
        _hover.Children.Clear();
        double width = ActualWidth, height = ActualHeight - BottomAxis;
        if (_points.Count == 0 || width <= LeftAxis || height <= 0) return;
        var b = Bounds();

        // Grid lines with ratings.
        for (int i = 0; i <= 3; i++)
        {
            double value = b.Lo + (b.Hi - b.Lo) * i / 3;
            double y = height * (1 - i / 3.0);
            _canvas.Children.Add(new Line { X1 = LeftAxis, X2 = width, Y1 = y, Y2 = y, Stroke = Faint, StrokeThickness = 1 });
            AddText(Math.Round(value).ToString(CultureInfo.CurrentCulture), 0, y - 8, LeftAxis - 6, TextAlignment.Right);
        }
        // Dates at both ends.
        AddText(b.Start.ToString("MMM yyyy", CultureInfo.CurrentCulture), LeftAxis, height + 3, 100, TextAlignment.Left);
        AddText(b.End.ToString("MMM yyyy", CultureInfo.CurrentCulture), width - 100, height + 3, 100, TextAlignment.Right);

        var line = new Polyline { Stroke = Accent, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        var area = new Polygon { Fill = Accent, Opacity = 0.15 };
        area.Points.Add(new Point(Map(_points[0], b).X, height));
        foreach (var p in _points)
        {
            var point = Map(p, b);
            line.Points.Add(point);
            area.Points.Add(point);
        }
        area.Points.Add(new Point(Map(_points[^1], b).X, height));
        _canvas.Children.Add(area);
        _canvas.Children.Add(line);
    }

    private void AddText(string text, double x, double y, double width, TextAlignment alignment)
    {
        var block = new TextBlock { Text = text, FontSize = 11, Opacity = 0.6, Width = width, TextAlignment = alignment };
        Canvas.SetLeft(block, x);
        Canvas.SetTop(block, y);
        _canvas.Children.Add(block);
    }

    private void ShowHover(Point at)
    {
        _hover.Children.Clear();
        if (_points.Count == 0) return;
        var b = Bounds();
        var nearest = _points.MinBy(p => Math.Abs(Map(p, b).X - at.X));
        var point = Map(nearest, b);
        double height = ActualHeight - BottomAxis;
        _hover.Children.Add(new Line { X1 = point.X, X2 = point.X, Y1 = 0, Y2 = height, Stroke = Faint, StrokeThickness = 1 });
        var dot = new Ellipse { Width = 9, Height = 9, Fill = Accent, Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 2 };
        Canvas.SetLeft(dot, point.X - 4.5);
        Canvas.SetTop(dot, point.Y - 4.5);
        _hover.Children.Add(dot);

        var label = new Border
        {
            Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorTertiaryBrush"],
            BorderBrush = Faint,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 3, 6, 3),
            Child = new TextBlock { Text = $"{nearest.Rating}  ·  {nearest.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}", FontSize = 12 },
        };
        Canvas.SetLeft(label, Math.Min(point.X + 8, ActualWidth - 150));
        Canvas.SetTop(label, Math.Max(0, point.Y - 30));
        _hover.Children.Add(label);
    }
}
