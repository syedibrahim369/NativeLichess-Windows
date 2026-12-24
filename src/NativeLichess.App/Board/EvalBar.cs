using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace NativeLichess.Board;

/// <summary>
/// The vertical bar beside the board: White's share grows from White's side of the board.
/// Changes slide smoothly, as on lichess.org.
/// </summary>
public sealed class EvalBar : UserControl
{
    private readonly ScaleTransform _scale = new() { ScaleY = 0.5 };
    private readonly Rectangle _white;
    private double _share = 0.5;
    private bool _whiteAtBottom = true;

    public EvalBar()
    {
        _white = new Rectangle
        {
            Fill = new SolidColorBrush(BoardTheme.Hex(0xF2F2F2)),
            RenderTransform = _scale,
            RenderTransformOrigin = new Point(0, 1),
        };
        var middle = new Rectangle
        {
            Height = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = new SolidColorBrush(BoardTheme.Hex(0xD85000, 0.7)),
        };
        var grid = new Grid { Background = new SolidColorBrush(BoardTheme.Hex(0x403D39)) };
        grid.Children.Add(_white);
        grid.Children.Add(middle);
        Content = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(BoardTheme.Hex(0x808080, 0.55)), // so White's part shows on a light window
            Child = grid,
        };
    }

    /// <summary>Sets White's share (0 to 1) and which end White's part grows from.</summary>
    public void Set(double share, bool whiteAtBottom, bool animate = true)
    {
        share = Math.Clamp(share, 0, 1);
        if (whiteAtBottom != _whiteAtBottom)
        {
            _whiteAtBottom = whiteAtBottom;
            _white.RenderTransformOrigin = new Point(0, whiteAtBottom ? 1 : 0);
        }
        if (share == _share) return;
        _share = share;

        if (!animate)
        {
            _scale.ScaleY = share;
            return;
        }
        var animation = new DoubleAnimation
        {
            To = share,
            Duration = TimeSpan.FromMilliseconds(400),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, _scale);
        Storyboard.SetTargetProperty(animation, nameof(ScaleTransform.ScaleY));
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }
}
