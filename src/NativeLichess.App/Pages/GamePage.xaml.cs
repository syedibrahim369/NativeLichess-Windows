using NativeLichess.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Board;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Play;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>
/// A live Lichess game through the Board API: the board with both clocks, premoves, optional move
/// confirmation, offers, chat, and the end-of-game buttons. The navigation parameter is the game id.
/// </summary>
public sealed partial class GamePage : Page
{
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private LiveGameState _state = new("");
    private CancellationTokenSource? _stream;
    private bool _flipped;
    private int? _viewPly;              // null = following the live position
    private Move? _pending;             // waiting for "Confirm move"
    private PremoveRequest? _premove;
    private long _opponentGoneAt;
    private bool _connected;
    private int _chatShown;

    public GamePage()
    {
        InitializeComponent();
        Board.MovePlayed += OnBoardMove;
        Board.PremoveChanged += OnPremoveChanged;
        Board.AllowShapes = true;
        Moves.EmptyText = "Waiting for the first move…";
        Moves.PlySelected += (_, ply) => GoTo(ply);
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        _clockTimer.Tick += (_, _) => UpdateClocks();
    }

    private static LichessClient Client => AccountService.Current.Client;

    private Game Game => _state.Game;

    private int DisplayedPly => _viewPly ?? Game.PlyCount;

    private bool ViewingLive => _viewPly is null;

    private ChessColor Orientation => _flipped ? _state.MyColor.Opposite() : _state.MyColor;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        string id = e.Parameter as string ?? "";
        _state = new LiveGameState(id);
        PlayService.Current.ActiveGameId = id;
        GameInfo.Text = "Connecting…";
        _stream = new CancellationTokenSource();
        _ = RunStreamAsync(_stream.Token);
        _clockTimer.Start();
        Board.Focus(FocusState.Programmatic);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _stream?.Cancel();
        _stream = null;
        _clockTimer.Stop();
    }

    // ------------------------------------------------------------------ stream

    private async Task RunStreamAsync(CancellationToken ct)
    {
        string? myId = AccountService.Current.Account?.Id;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await foreach (string line in Client.GameStreamAsync(_state.GameId, ct))
                {
                    SetConnected(true);
                    int before = Game.PlyCount;
                    var change = _state.HandleLine(line, myId);
                    OnStateChanged(change, before);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (LichessException ex)
            {
                if (ex.StatusCode == 404)
                {
                    ShowError("This game doesn't exist, or it isn't yours to play.");
                    SetConnected(false);
                    return;
                }
                if (!ct.IsCancellationRequested) ShowError(ex.Message);
            }
            SetConnected(false);
            if (_state.IsOver) return;
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private bool _endSoundPlayed;

    private void OnStateChanged(LiveGameChange change, int pliesBefore)
    {
        switch (change)
        {
            case LiveGameChange.Full:
                TopBar.SetPlayer(Orientation == ChessColor.White ? _state.Black : _state.White, Orientation.Opposite());
                BottomBar.SetPlayer(Orientation == ChessColor.White ? _state.White : _state.Black, Orientation);
                Board.Orientation = Orientation;
                string speed = _state.Speed is { Length: > 0 } s ? char.ToUpperInvariant(s[0]) + s[1..] : "Game";
                GameInfo.Text = $"{(_state.Rated ? "Rated" : "Casual")} · {speed}{(_state.IsChess960 ? " · Chess960" : "")}";
                ChatPanel.Visibility = _state.IsPlayer && !_state.AgainstAi ? Visibility.Visible : Visibility.Collapsed;
                _chatShown = 0;
                ChatLines.Children.Clear();
                RenderChat();
                Refresh(animate: false);
                break;

            case LiveGameChange.State:
                if (_viewPly is int v && v >= Game.PlyCount) _viewPly = null;
                if (_state.IsOver) { _premove = null; _pending = null; Board.Premove = null; }
                // Slide the piece only for a single new move while following the game.
                Refresh(animate: ViewingLive && Game.PlyCount == pliesBefore + 1);
                PlayPremoveIfPossible();
                // After the last move's own sound, which this one replaces.
                if (_state.IsOver && !_endSoundPlayed) { _endSoundPlayed = true; Sounds.GameEnd(); }
                break;

            case LiveGameChange.Chat:
                RenderChat();
                break;

            case LiveGameChange.OpponentGone:
                _opponentGoneAt = Environment.TickCount64;
                RenderNotices();
                break;
        }
        PlayService.Current.ReportGame(_state.GameId, _state.IsLiveAgainstHuman);
    }

    private void SetConnected(bool connected)
    {
        if (_connected == connected) return;
        _connected = connected;
        ConnectionDot.Fill = new SolidColorBrush(connected ? BoardTheme.Hex(0x629924) : BoardTheme.Hex(0xE69F00));
        ToolTipService.SetToolTip(ConnectionDot, connected ? "Connected" : "Reconnecting…");
    }

    // ------------------------------------------------------------------ moves

    private void OnBoardMove(object? sender, Move move)
    {
        if (!ViewingLive || !_state.IsMyTurn) return;
        if (AppSettings.Current.ConfirmMoves)
        {
            _pending = move;
            Refresh(animate: false);
            return;
        }
        Send(move);
    }

    private async void Send(Move move)
    {
        if (!_state.PlayLocal(move)) return;
        _viewPly = null;
        Refresh(animate: false);
        try
        {
            await Client.BoardMoveAsync(_state.GameId, move.ToUci(_state.IsChess960));
        }
        catch (LichessException ex)
        {
            ShowError(ex.ShortMessage);
            _state.RevertToServer();
            Refresh(animate: false);
        }
    }

    private void OnPremoveChanged(object? sender, PremoveRequest? request)
    {
        _premove = request;
        Board.Premove = request;
        RenderNotices();
    }

    /// <summary>Plays the queued premove as soon as it's our turn; drops it if it isn't legal then.</summary>
    private void PlayPremoveIfPossible()
    {
        if (_premove is not PremoveRequest pm || !_state.IsMyTurn) return;
        _premove = null;
        Board.Premove = null;
        if (_state.LivePosition.ResolvePremove(pm.From, pm.To, pm.Promotion) is Move move) Send(move);
        RenderNotices();
    }

    private void OnConfirmPending(object sender, RoutedEventArgs e) => ConfirmPending();

    private void OnCancelPending(object sender, RoutedEventArgs e) => CancelPending();

    private void ConfirmPending()
    {
        if (_pending is not Move move) return;
        _pending = null;
        Send(move);
    }

    private void CancelPending()
    {
        if (_pending is null) return;
        _pending = null;
        Refresh(animate: false);
    }

    // ------------------------------------------------------------------ rendering

    private void Refresh(bool animate)
    {
        Position position;
        Move? last;
        if (_pending is Move pending && ViewingLive)
        {
            position = _state.LivePosition.Play(pending);
            last = pending;
        }
        else
        {
            position = Game.Positions[DisplayedPly];
            last = DisplayedPly > 0 ? Game.Moves[DisplayedPly - 1] : null;
        }

        Board.SetPosition(position, last, animate);
        TopBar.SetMaterial(position, Orientation.Opposite());
        BottomBar.SetMaterial(position, Orientation);
        bool live = ViewingLive && _pending is null;
        Board.Movable = live && _state.IsMyTurn ? _state.MyColor : null;
        Board.PremoveColor = live && _state.IsPlayer && !_state.IsOver ? _state.MyColor : null;
        ConfirmBar.Visibility = _pending is null ? Visibility.Collapsed : Visibility.Visible;

        Moves.Show(Game, DisplayedPly);
        ResultCard.Visibility = _state.IsOver ? Visibility.Visible : Visibility.Collapsed;
        ScoreText.Text = _state.Score;
        ResultText.Text = _state.ResultText ?? "";
        RenderNotices();
        RenderActions();
        UpdateClocks();
        LayoutBoard();
    }

    private void UpdateClocks()
    {
        var top = Orientation.Opposite();
        TopBar.SetClock(_state.SecondsLeft(top), _state.ClockRunning && _state.LivePosition.SideToMove == top);
        BottomBar.SetClock(_state.SecondsLeft(Orientation), _state.ClockRunning && _state.LivePosition.SideToMove == Orientation);
        if (_state.OpponentGone && _state.ClaimWinInSeconds > 0) RenderNotices();
    }

    private void RenderNotices()
    {
        Notices.Children.Clear();
        if (_premove is not null && !_state.IsOver)
            Notices.Children.Add(new TextBlock { Text = "Premove set. Click the board to cancel it.", Opacity = 0.7 });

        if (_state.IsOver || !_state.IsPlayer) return;
        var opponent = _state.MyColor.Opposite();
        if (_state.DrawOffer == opponent)
            Notices.Children.Add(OfferRow("Your opponent offers a draw.", "draw/yes", "draw/no"));
        if (_state.TakebackOffer == opponent)
            Notices.Children.Add(OfferRow("Your opponent asks to take back a move.", "takeback/yes", "takeback/no"));
        if (_state.DrawOffer == _state.MyColor)
            Notices.Children.Add(new TextBlock { Text = "Draw offer sent.", Opacity = 0.7 });
        if (_state.TakebackOffer == _state.MyColor)
            Notices.Children.Add(new TextBlock { Text = "Takeback proposal sent.", Opacity = 0.7 });

        if (_state.OpponentGone)
        {
            int wait = Math.Max(0, (_state.ClaimWinInSeconds ?? 0) - (int)((Environment.TickCount64 - _opponentGoneAt) / 1000));
            var claim = new Button { Content = "Claim victory", IsEnabled = wait == 0, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            claim.Click += (_, _) => Act("claim-victory");
            Notices.Children.Add(NoticeRow(
                wait == 0 ? "Your opponent left the game." : $"Your opponent left the game. You can claim victory in {wait} s.",
                BoardTheme.Hex(0xE69F00, 0.18), claim));
        }
    }

    private Border OfferRow(string text, string yes, string no)
    {
        var accept = new Button { Content = "Accept", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        accept.Click += (_, _) => Act(yes);
        var decline = new Button { Content = "Decline" };
        decline.Click += (_, _) => Act(no);
        return NoticeRow(text, BoardTheme.Hex(0xE6C300, 0.16), accept, decline);
    }

    private static Border NoticeRow(string text, Windows.UI.Color background, params Button[] buttons)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        for (int i = 0; i < buttons.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(buttons[i], i + 1);
            grid.Children.Add(buttons[i]);
        }
        return new Border { Background = new SolidColorBrush(background), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Child = grid };
    }

    private void RenderActions()
    {
        Actions.Children.Clear();
        Actions.ColumnDefinitions.Clear();
        var buttons = new List<Button>();

        if (_state.IsOver)
        {
            var review = ActionButton("", "Review", () =>
                App.MainWindow?.OpenAnalysis(new AnalysisRequest(Game, _state.MyColor, _state.Title, AtEnd: false, Review: true)));
            ToolTipService.SetToolTip(review, "Game Review: check every move with Stockfish");
            buttons.Add(review);
            buttons.Add(ActionButton("", "Analyze", OpenInAnalysis));
            buttons.Add(ActionButton("", "New game", () => App.MainWindow?.ShowLobby()));
        }
        else if (_state.IsPlayer && _state.HasLoaded)
        {
            if (Game.PlyCount < 2)
            {
                buttons.Add(ActionButton("", "Abort", () => Act("abort")));
            }
            else
            {
                var takeback = ActionButton("", "Takeback", () => Act("takeback/yes"));
                takeback.IsEnabled = _state.TakebackOffer != _state.MyColor;
                var draw = ActionButton("", "Draw", () => Act("draw/yes"));
                draw.IsEnabled = _state.DrawOffer != _state.MyColor;
                ToolTipService.SetToolTip(draw, "Offer a draw");
                buttons.Add(takeback);
                buttons.Add(draw);
                buttons.Add(ActionButton("", "Resign", ConfirmResign));
            }
        }

        for (int i = 0; i < buttons.Count; i++)
        {
            Actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(buttons[i], i);
            Actions.Children.Add(buttons[i]);
        }
    }

    private static Button ActionButton(string glyph, string text, Action? onClick)
    {
        var content = new StackPanel { Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 14 });
        content.Children.Add(new TextBlock { Text = text });
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 8, 8, 8) };
        if (onClick is not null) button.Click += (_, _) => onClick();
        return button;
    }

    private async void Act(string action)
    {
        try
        {
            await Client.BoardActionAsync(_state.GameId, action);
        }
        catch (LichessException ex)
        {
            ShowError(ex.ShortMessage);
        }
    }

    private async void ConfirmResign()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Resign this game?",
            Content = "Your opponent wins the game.",
            PrimaryButtonText = "Resign",
            CloseButtonText = "Keep playing",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowOneAsync() == ContentDialogResult.Primary) Act("resign");
    }

    private void OpenInAnalysis() =>
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(Game, _state.MyColor, _state.Title, AtEnd: true));

    // ------------------------------------------------------------------ chat

    private void RenderChat()
    {
        for (; _chatShown < _state.Chat.Count; _chatShown++)
        {
            var (user, text) = _state.Chat[_chatShown];
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
            line.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = user + " ", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            line.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text });
            ChatLines.Children.Add(line);
        }
        ChatScroller.ChangeView(null, double.MaxValue, null, disableAnimation: true);
    }

    private async void OnChatKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        string text = ChatBox.Text.Trim();
        if (text.Length == 0) return;
        ChatBox.Text = "";
        try { await Client.BoardChatAsync(_state.GameId, text); }
        catch (LichessException ex) { ShowError(ex.ShortMessage); }
    }

    // ------------------------------------------------------------------ navigation and layout

    private void GoTo(int ply)
    {
        ply = Math.Clamp(ply, 0, Game.PlyCount);
        int? target = ply == Game.PlyCount ? null : ply;
        if (target == _viewPly) return;
        bool forwardOne = ply == DisplayedPly + 1;
        _viewPly = target;
        Refresh(animate: forwardOne);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(DisplayedPly - 1); break;
            case VirtualKey.Right: GoTo(DisplayedPly + 1); break;
            case VirtualKey.Home or VirtualKey.Up: GoTo(0); break;
            case VirtualKey.End or VirtualKey.Down: GoTo(Game.PlyCount); break;
            case VirtualKey.F: Flip(); break;
            case VirtualKey.Escape when _pending is not null: CancelPending(); break;
            case VirtualKey.Enter when _pending is not null: ConfirmPending(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Flip()
    {
        _flipped = !_flipped;
        Board.Orientation = Orientation;
        TopBar.SetPlayer(Orientation == ChessColor.White ? _state.Black : _state.White, Orientation.Opposite());
        BottomBar.SetPlayer(Orientation == ChessColor.White ? _state.White : _state.Black, Orientation);
        UpdateClocks();
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e) => LayoutBoard();

    /// <summary>The board is square and leaves room for the two player bars (and the confirm bar).</summary>
    private void LayoutBoard()
    {
        double bars = 2 * 44 + 3 * 6 + (ConfirmBar.Visibility == Visibility.Visible ? 40 : 0);
        double size = Math.Max(160, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight - bars)));
        Board.Width = size;
        Board.Height = size;
        TopBar.Width = size;
        BottomBar.Width = size;
        ConfirmBar.Width = size;
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private void OnLobby(object sender, RoutedEventArgs e) => App.MainWindow?.ShowLobby();

    private void OnFlip(object sender, RoutedEventArgs e) => Flip();

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e) =>
        await Launcher.LaunchUriAsync(new Uri($"https://lichess.org/{_state.GameId}"));

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(0);

    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(DisplayedPly - 1);

    private void OnNext(object sender, RoutedEventArgs e) => GoTo(DisplayedPly + 1);

    private void OnLast(object sender, RoutedEventArgs e) => GoTo(Game.PlyCount);
}
