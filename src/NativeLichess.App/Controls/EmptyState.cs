using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NativeLichess.Controls;

/// <summary>What an empty panel shows instead of nothing: a large icon, a title and what to do next.</summary>
public sealed partial class EmptyState : UserControl
{
    private readonly FontIcon _icon = new() { FontSize = 40, Opacity = 0.45, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { Opacity = 0.65, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };

    public EmptyState()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        var panel = new StackPanel { Spacing = 4, MaxWidth = 320, Padding = new Thickness(16) };
        panel.Children.Add(_icon);
        panel.Children.Add(_title);
        panel.Children.Add(_text);
        Content = panel;
    }

    public string Glyph { get => _icon.Glyph; set => _icon.Glyph = value; }

    public string Title { get => _title.Text; set => _title.Text = value; }

    public string Text { get => _text.Text; set => _text.Text = value; }
}