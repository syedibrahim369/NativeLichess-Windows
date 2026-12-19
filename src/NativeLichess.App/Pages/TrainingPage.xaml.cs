using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess.Engine;
using NativeLichess.Lichess.Training;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>Training: a coordinates trainer and endgame practice against Stockfish.</summary>
public sealed partial class TrainingPage : Page
{
    private static readonly TimeSpan RunLength = TimeSpan.FromSeconds(30);

    private readonly Border[] _cells = new Border[64];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private CoordinateRun? _run;
    private ChessColor _orientation = ChessColor.White;
    private string _typed = "";
    private int? _flashSquare;
    private bool _flashGood;

    public TrainingPage()
    {
        InitializeComponent();
        SectionPicker.Items = ["Coordinates", "Endgames"];
        SectionPicker.SelectedIndex = 0;
        SectionPicker.SelectionChanged += (_, _) => ShowSection();

        CoordModePicker.Items = ["Find the square", "Name the square"];
        CoordModePicker.SelectedIndex = Math.Clamp(AppSettings.Current.CoordinateMode, 0, 1);
        CoordModePicker.SelectionChanged += (_, i) => { AppSettings.Current.CoordinateMode = i; StopRun(); _run = null; CoordResult.Visibility = Visibility.Collapsed; ShowCoordinates(); };
        CoordSidePicker.Items = ["White", "Black", "Random"];
        CoordSidePicker.SelectedIndex = Math.Clamp(AppSettings.Current.CoordinateSide, 0, 2);
        CoordSidePicker.SelectionChanged += (_, i) => { AppSettings.Current.CoordinateSide = i; StopRun(); PickOrientation(); RenderBoard(); };

        BuildBoard();
        BuildNamePad();
        _timer.Tick += (_, _) => Tick();
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        Unloaded += (_, _) => StopRun();
        PickOrientation();
        ShowCoordinates();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is "endgames") SectionPicker.SelectedIndex = 1;
        ShowSection();
    }

    private void ShowSection()
    {
        bool endgames = SectionPicker.SelectedIndex == 1;
        CoordinatesView.Visibility = endgames ? Visibility.Collapsed : Visibility.Visible;
        EndgamesView.Visibility = endgames ? Visibility.Visible : Visibility.Collapsed;
        if (endgames)
        {
            StopRun();
            ShowEndgames();
        }
        else
        {
            RenderBoard();
        }
    }

    // ------------------------------------------------------------------ coordinates: board

    private CoordinateMode Mode => CoordModePicker.SelectedIndex == 1 ? CoordinateMode.NameSquare : CoordinateMode.FindSquare;

    private void PickOrientation() => _orientation = AppSettings.Current.CoordinateSide switch
    {
        1 => ChessColor.Black,
        2 => Random.Shared.Next(2) == 0 ? ChessColor.White : ChessColor.Black,
        _ => ChessColor.White,
    };

    private void BuildBoard()
    {
        for (int i = 0; i < 8; i++)
        {
            CoordBoard.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            CoordBoard.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (int cell = 0; cell < 64; cell++)
        {
            var border = new Border();
            Grid.SetRow(border, cell / 8);
            Grid.SetColumn(border, cell % 8);
            _cells[cell] = border;
            CoordBoard.Children.Add(border);
        }
    }

    private int SquareAt(int row, int column) => _orientation == ChessColor.White
        ? Squares.Make(column, 7 - row)
        : Squares.Make(7 - column, row);

    private void RenderBoard()
    {
        var theme = BoardTheme.Find(AppSettings.Current.BoardTheme);
        bool running = _run is not null && _timer.IsEnabled;
        for (int cell = 0; cell < 64; cell++)
        {
            int square = SquareAt(cell / 8, cell % 8);
            var color = Squares.IsLight(square) ? theme.Light : theme.Dark;
            if (_flashSquare == square)
                color = _flashGood ? BoardTheme.Hex(0x629924) : BoardTheme.Hex(0xCC3333);
            else if (running && Mode == CoordinateMode.NameSquare && _run!.Target == square)
                color = BoardTheme.Hex(0x3692E7);
            _cells[cell].Background = new SolidColorBrush(color);
        }

        bool showTarget = running && Mode == CoordinateMode.FindSquare;
        TargetOverlay.Visibility = showTarget ? Visibility.Visible : Visibility.Collapsed;
        if (showTarget)
        {
            TargetText.Text = Squares.Name(_run!.Target);
            UpcomingText.Text = Squares.Name(_run.Upcoming);
        }
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(200, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight) / 8) * 8);
        CoordBoard.Width = size;
        CoordBoard.Height = size;
        TargetText.FontSize = size / 5;
        UpcomingText.FontSize = size / 9;
        TargetOverlay.Margin = new Thickness(0, size / 2 - size / 7, 0, 0);
    }

    private void OnBoardPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_run is null || !_timer.IsEnabled || Mode != CoordinateMode.FindSquare) return;
        var p = e.GetCurrentPoint(CoordBoard).Position;
        double cell = CoordBoard.ActualWidth / 8;
        int column = (int)(p.X / cell), row = (int)(p.Y / cell);
        if ((uint)column > 7 || (uint)row > 7) return;
        Answer(SquareAt(row, column));
        e.Handled = true;
    }

    // ------------------------------------------------------------------ coordinates: run

    private void ShowCoordinates()
    {
        CoordIntro.Text = Mode == CoordinateMode.FindSquare
            ? "A square's name appears on the board. Click that square, as many as you can in 30 seconds."
            : "A square lights up. Type its name (like e4) or pick it below, as many as you can in 30 seconds.";
        NamePad.Visibility = Mode == CoordinateMode.NameSquare ? Visibility.Visible : Visibility.Collapsed;
        int best = Mode == CoordinateMode.FindSquare ? AppSettings.Current.CoordinateBestFind : AppSettings.Current.CoordinateBestName;
        CoordBest.Text = best > 0 ? best.ToString() : "–";
        CoordScore.Text = _run?.Score.ToString() ?? "0";
        CoordTimer.Maximum = RunLength.TotalSeconds;
        CoordTimer.Value = _run is null ? RunLength.TotalSeconds : _run.TimeLeft(DateTimeOffset.Now).TotalSeconds;
        CoordStartText.Text = _timer.IsEnabled ? "Stop" : _run is null ? "Start" : "Play again";
        TypedText.Text = _typed;
        RenderBoard();
    }

    private void OnCoordStart(object sender, RoutedEventArgs e)
    {
        if (_timer.IsEnabled) { StopRun(); ShowCoordinates(); }
        else StartRun();
    }

    private void StartRun()
    {
        if (AppSettings.Current.CoordinateSide == 2) PickOrientation();
        _run = new CoordinateRun(Mode, RunLength, DateTimeOffset.Now);
        _typed = "";
        _flashSquare = null;
        CoordResult.Visibility = Visibility.Collapsed;
        _timer.Start();
        ShowCoordinates();
        Focus(FocusState.Programmatic);
    }

    private void StopRun()
    {
        _timer.Stop();
        _typed = "";
    }

    private void Tick()
    {
        if (_run is null) return;
        var now = DateTimeOffset.Now;
        CoordTimer.Value = _run.TimeLeft(now).TotalSeconds;
        if (!_run.IsOver(now)) return;
        _timer.Stop();
        FinishRun();
    }

    private void FinishRun()
    {
        if (_run is null) return;
        int score = _run.Score;
        bool find = _run.Mode == CoordinateMode.FindSquare;
        int best = find ? AppSettings.Current.CoordinateBestFind : AppSettings.Current.CoordinateBestName;
        bool record = score > best;
        if (record)
        {
            if (find) AppSettings.Current.CoordinateBestFind = score;
            else AppSettings.Current.CoordinateBestName = score;
            Sounds.GameEnd();
        }
        CoordResult.Text = (record && best > 0 ? $"New best: {score}! " : $"{score} {(score == 1 ? "square" : "squares")} in 30 seconds. ")
            + (_run.Mistakes > 0 ? $"{_run.Mistakes} {(_run.Mistakes == 1 ? "mistake" : "mistakes")}." : "No mistakes.");
        CoordResult.Visibility = Visibility.Visible;
        _flashSquare = null;
        _typed = "";
        ShowCoordinates();
    }

    private void Answer(int square)
    {
        if (_run is null) return;
        int target = _run.Target;
        bool right = _run.Answer(square, DateTimeOffset.Now);
        if (!right) Sounds.Error();
        // Flash the clicked square (find) or the lit one (name): green if right, red if not.
        _flashSquare = Mode == CoordinateMode.FindSquare ? square : target;
        _flashGood = right;
        CoordScore.Text = _run.Score.ToString();
        RenderBoard();
        var flashed = _flashSquare;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            await Task.Delay(180);
            if (_flashSquare != flashed) return;
            _flashSquare = null;
            RenderBoard();
        });
    }

    // ------------------------------------------------------------------ coordinates: naming

    private void BuildNamePad()
    {
        for (int i = 0; i < 8; i++)
        {
            char file = (char)('a' + i), rank = (char)('1' + i);
            FilePad.Children.Add(PadButton(file));
            RankPad.Children.Add(PadButton(rank));
        }
    }

    private Button PadButton(char c)
    {
        var button = new Button { Content = c.ToString(), Width = 34, Padding = new Thickness(0, 4, 0, 4), FontFamily = new FontFamily("Consolas"), FontWeight = FontWeights.SemiBold };
        button.Click += (_, _) => Type(c);
        return button;
    }

    private void Type(char c)
    {
        if (_run is null || !_timer.IsEnabled || Mode != CoordinateMode.NameSquare) return;
        if (c is >= 'a' and <= 'h') _typed = c.ToString();
        else if (c is >= '1' and <= '8' && _typed.Length == 1)
        {
            _typed += c;
            if (Squares.TryParse(_typed.AsSpan(), out int square)) Answer(square);
            _typed = "";
        }
        TypedText.Text = _typed;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (CoordinatesView.Visibility != Visibility.Visible) return;
        if (e.Key == VirtualKey.Enter && !_timer.IsEnabled)
        {
            StartRun();
            e.Handled = true;
            return;
        }
        if (e.Key == VirtualKey.Escape && _timer.IsEnabled)
        {
            StopRun();
            ShowCoordinates();
            e.Handled = true;
            return;
        }
        if (e.Key is >= VirtualKey.A and <= VirtualKey.H) { Type((char)('a' + (e.Key - VirtualKey.A))); e.Handled = true; }
        else if (e.Key is >= VirtualKey.Number1 and <= VirtualKey.Number8) { Type((char)('1' + (e.Key - VirtualKey.Number1))); e.Handled = true; }
        else if (e.Key is >= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad8) { Type((char)('1' + (e.Key - VirtualKey.NumberPad1))); e.Handled = true; }
        else if (e.Key == VirtualKey.Back) { _typed = ""; TypedText.Text = ""; e.Handled = true; }
    }

    // ------------------------------------------------------------------ endgames

    private void ShowEndgames()
    {
        var done = AppSettings.Current.EndgamesDone.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        bool engine = OfflinePlay.EngineAvailable;
        EngineMissing.Visibility = engine ? Visibility.Collapsed : Visibility.Visible;
        int count = Endgames.All.Count(e => done.Contains(e.Id));
        EndgameProgress.Text = $"{count} of {Endgames.All.Count} done";

        EndgameList.Children.Clear();
        string? group = null;
        foreach (var e in Endgames.All)
        {
            if (e.Group != group)
            {
                group = e.Group;
                EndgameList.Children.Add(new TextBlock
                {
                    Text = group,
                    Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                    Margin = new Thickness(0, 10, 0, 2),
                });
            }
            EndgameList.Children.Add(EndgameRow(e, done.Contains(e.Id), engine));
        }
    }

    private Border EndgameRow(EndgamePractice e, bool done, bool engine)
    {
        var grid = new Grid { ColumnSpacing = 14, Padding = new Thickness(12, 8, 12, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tick = new FontIcon
        {
            Glyph = done ? "\uE73E" : "\uE739",
            FontSize = 16,
            Foreground = done ? new SolidColorBrush(BoardTheme.Hex(0x629924)) : null,
            Opacity = done ? 1 : 0.35,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(tick, done ? "Done" : "Not done yet");
        grid.Children.Add(tick);

        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = e.Name, FontWeight = FontWeights.SemiBold });
        string side = e.PlayerColor == ChessColor.White ? "White" : "Black";
        text.Children.Add(new TextBlock { Text = $"{e.GoalText} as {side}. {e.Tip}", Opacity = 0.7, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var play = new Button { Content = done ? "Practise again" : "Practise", IsEnabled = engine && !PlayService.Current.EngineLocked, VerticalAlignment = VerticalAlignment.Center };
        if (!done) play.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        play.Click += async (_, _) => await StartEndgameAsync(e);
        Grid.SetColumn(play, 2);
        grid.Children.Add(play);

        return new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
        };
    }

    private bool _dialogOpen;

    private async Task StartEndgameAsync(EndgamePractice e)
    {
        if (_dialogOpen) return;
        if (OfflinePlay.Current is { IsOver: false } current && current.PracticeId != e.Id)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Start this endgame?",
                Content = "Your unfinished game against Stockfish will be deleted.",
                PrimaryButtonText = "Start",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            _dialogOpen = true;
            try { if (await dialog.ShowAsync() != ContentDialogResult.Primary) return; }
            finally { _dialogOpen = false; }
        }
        OfflinePlay.Start(new OfflineGame(e.Start, e.PlayerColor, OfflineGame.Levels.Length) { PracticeId = e.Id });
        App.MainWindow?.OpenOfflineGame();
    }
}
