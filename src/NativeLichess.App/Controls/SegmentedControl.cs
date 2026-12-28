using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace NativeLichess.Controls;

/// <summary>
/// Joined segments where exactly one is on, like a macOS segmented picker: one track, with the selected
/// segment raised on it (see Segment and SegmentTrack in Styles.xaml).
/// </summary>
public sealed partial class SegmentedControl : UserControl
{
    private readonly Grid _panel = new() { ColumnSpacing = 1 };
    private readonly Border _track;
    private readonly List<ToggleButton> _buttons = [];
    private int _selectedIndex = -1;
    private bool _updating;
    private bool _fill;

    public SegmentedControl()
    {
        IsTabStop = false;
        _track = new Border
        {
            Style = (Style)Application.Current.Resources["SegmentTrack"],
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _panel,
        };
        Content = _track;
    }

    public event EventHandler<int>? SelectionChanged;

    /// <summary>Stretches across the space available, with segments of equal width (for side panels).</summary>
    public bool Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            _track.HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            SizeColumns();
        }
    }

    /// <summary>The labels, one segment each.</summary>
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
                var button = new ToggleButton { Content = value[i], Style = (Style)Application.Current.Resources["Segment"] };
                button.Click += (_, _) => Select(index, raise: true);
                Grid.SetColumn(button, i);
                _buttons.Add(button);
                _panel.Children.Add(button);
            }
            SizeColumns();
            Select(Math.Clamp(_selectedIndex, 0, Math.Max(0, value.Count - 1)), raise: false);
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => Select(value, raise: false);
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _buttons.Count ? (string)_buttons[_selectedIndex].Content : null;

    private void SizeColumns()
    {
        _panel.ColumnDefinitions.Clear();
        foreach (var button in _buttons)
        {
            _panel.ColumnDefinitions.Add(new ColumnDefinition { Width = _fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            // Equal columns already space the labels out; the usual side padding would clip the longer ones.
            if (_fill) button.Padding = new Thickness(2, button.Padding.Top, 2, button.Padding.Bottom);
            else button.ClearValue(PaddingProperty);
        }
    }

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