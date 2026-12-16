using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Services;

namespace NativeLichess.Pages;

public sealed partial class SettingsPage : Page
{
    private readonly AppSettings _settings = AppSettings.Current;
    private Game _previewGame = new();

    public SettingsPage()
    {
        InitializeComponent();

        foreach (var theme in BoardTheme.All)
        {
            var swatch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var squares = new StackPanel { Orientation = Orientation.Horizontal };
            squares.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(theme.Light) });
            squares.Children.Add(new Rectangle { Width = 14, Height = 14, Fill = new SolidColorBrush(theme.Dark) });
            swatch.Children.Add(squares);
            swatch.Children.Add(new TextBlock { Text = theme.Name });
            ThemeBox.Items.Add(new ComboBoxItem { Content = swatch, Tag = theme.Id });
            if (theme.Id == _settings.BoardTheme) ThemeBox.SelectedIndex = ThemeBox.Items.Count - 1;
        }

        Bind(CoordinatesSwitch, () => _settings.ShowCoordinates, v => _settings.ShowCoordinates = v);
        Bind(SoundsSwitch, () => _settings.Sounds, v => _settings.Sounds = v);
        Bind(LegalMovesSwitch, () => _settings.ShowLegalMoves, v => _settings.ShowLegalMoves = v);
        Bind(AnimationSwitch, () => _settings.AnimateMoves, v => _settings.AnimateMoves = v);
        Bind(AutoQueenSwitch, () => _settings.AutoQueen, v => _settings.AutoQueen = v);
        Bind(PremovesSwitch, () => _settings.Premoves, v => _settings.Premoves = v);
        Bind(ConfirmMovesSwitch, () => _settings.ConfirmMoves, v => _settings.ConfirmMoves = v);
        Bind(NotificationsSwitch, () => _settings.Notifications, v => _settings.Notifications = v);

        Preview.SetPosition(_previewGame.Current, animate: false);
        Preview.Movable = _previewGame.Current.SideToMove;
        Preview.MovePlayed += (_, move) =>
        {
            _previewGame.Play(move);
            Preview.SetPosition(_previewGame.Current, move);
            Preview.Movable = _previewGame.Current.SideToMove;
            if (_previewGame.Status != GameStatus.Ongoing) _previewGame = new Game();
        };
    }

    private static void Bind(ToggleSwitch toggle, Func<bool> get, Action<bool> set)
    {
        toggle.IsOn = get();
        toggle.Toggled += (_, _) => set(toggle.IsOn);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string id }) _settings.BoardTheme = id;
    }
}
