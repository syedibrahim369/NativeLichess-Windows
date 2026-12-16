using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace NativeLichess.Controls;

/// <summary>A row of toggle buttons where exactly one is on, like a macOS segmented picker.</summary>
public sealed class SegmentedControl : UserControl
{
    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly List<ToggleButton> _buttons = [];
    private int _selectedIndex = -1;
    private bool _updating;

    public SegmentedControl()
    {
        Content = _panel;
    }

    public event EventHandler<int>? SelectionChanged;

    /// <summary>The labels, one button each.</summary>
    public IReadOnlyList<string> Items
    {
        get => _buttons.Select(b => (string)b.Content).ToList();
        set
        {
            _panel.Children.Clear();
            _buttons.Clear();
            for (int i = 0; i < value.Count; i++)
            {
                int index = i;
                var button = new ToggleButton { Content = value[i], MinWidth = 44, Padding = new Thickness(12, 5, 12, 6) };
                button.Click += (_, _) => Select(index, raise: true);
                _buttons.Add(button);
                _panel.Children.Add(button);
            }
            Select(Math.Clamp(_selectedIndex, 0, Math.Max(0, value.Count - 1)), raise: false);
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => Select(value, raise: false);
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _buttons.Count ? (string)_buttons[_selectedIndex].Content : null;

    private void Select(int index, bool raise)
    {
        if (_updating) return;
        _updating = true;
        bool changed = index != _selectedIndex;
        _selectedIndex = index;
        for (int i = 0; i < _buttons.Count; i++) _buttons[i].IsChecked = i == index;
        _updating = false;
        if (raise && changed) SelectionChanged?.Invoke(this, index);
    }
}
