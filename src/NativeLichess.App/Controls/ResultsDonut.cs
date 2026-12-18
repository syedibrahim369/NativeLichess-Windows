using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using Windows.Foundation;

namespace NativeLichess.Controls;

/// <summary>A ring split into wins (green), draws (grey) and losses (red), with the win share in the middle.</summary>
public sealed class ResultsDonut : UserControl
{
    private readonly Grid _grid = new();
    private int _win, _draw, _loss;

    public ResultsDonut()
    {
        Content = _grid;
        SizeChanged += (_, _) => Render();
    }

    public void Set(int win, int draw, int loss)
    {
        (_win, _draw, _loss) = (win, draw, loss);
        ToolTipService.SetToolTip(this, $"{win:N0} wins, {draw:N0} draws, {loss:N0} losses");
        Render();
    }

    private void Render()
    {
        _grid.Children.Clear();
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double thickness = size * 0.18, radius = (size - thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        int total = _win + _draw + _loss;
        var canvas = new Canvas();
        if (total == 0)
        {
            canvas.Children.Add(Arc(center, radius, 0, 359.99, BoardTheme.Hex(0x808080, 0.3), thickness));
        }
        else
        {
            double start = -90;
            foreach (var (count, color) in new[] { (_win, BoardTheme.Hex(0x629924)), (_draw, BoardTheme.Hex(0x8C8C8C)), (_loss, BoardTheme.Hex(0xCC3333)) })
            {
                if (count == 0) continue;
                double sweep = Math.Min(359.99, 360.0 * count / total);
                canvas.Children.Add(Arc(center, radius, start, sweep, color, thickness));
                start += sweep;
            }
        }
        _grid.Children.Add(canvas);

        var middle = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(new TextBlock
        {
            Text = total == 0 ? "–" : $"{Math.Round(100.0 * _win / total)}%",
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            FontSize = size * 0.2,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        middle.Children.Add(new TextBlock { Text = "wins", FontSize = 11, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center });
        _grid.Children.Add(middle);
    }

    private static Microsoft.UI.Xaml.Shapes.Path Arc(Point c, double r, double startDegrees, double sweepDegrees, Windows.UI.Color color, double thickness)
    {
        static Point On(Point c, double r, double degrees) =>
            new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180));

        var figure = new PathFigure { StartPoint = On(c, r, startDegrees), IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = On(c, r, startDegrees + sweepDegrees),
            Size = new Size(r, r),
            IsLargeArc = sweepDegrees > 180,
            SweepDirection = SweepDirection.Clockwise,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Stroke = new SolidColorBrush(color), StrokeThickness = thickness };
    }
}
