using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Chess;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Services;
using Windows.System;
using ChessColor = NativeLichess.Chess.Color;

namespace NativeLichess.Pages;

/// <summary>A player's studies: step through each chapter's moves with its comments.</summary>
public sealed partial class StudiesPage : Page
{
    private List<StudySummary> _studies = [];
    private string? _studyId;
    private readonly List<(string Name, Game Game, string? ChapterUrl)> _chapters = [];
    private Game? _game;
    private int _ply;
    private CancellationTokenSource? _load;

    public StudiesPage()
    {
        InitializeComponent();
        Board.Movable = null; // reading only; Analyse to play moves
        Moves.PlySelected += (_, ply) => GoTo(ply);
        Moves.EmptyText = "This chapter has no moves.";
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
    }

    private static LichessClient Client => AccountService.Current.Client;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (UserBox.Text.Length == 0 && AccountService.Current.Account?.Username is string me)
        {
            UserBox.Text = me;
            _ = LoadStudiesAsync(me);
        }
        else if (UserBox.Text.Length == 0)
        {
            StudyNote.Text = "Type a Lichess username to see their public studies.";
        }
    }

    // ------------------------------------------------------------------ studies

    private void OnUserKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        OnLoadUser(sender, e);
    }

    private void OnLoadUser(object sender, RoutedEventArgs e)
    {
        string name = UserBox.Text.Trim();
        if (name.Length > 0) _ = LoadStudiesAsync(name);
    }

    private async Task LoadStudiesAsync(string username)
    {
        _load?.Cancel();
        var cts = _load = new CancellationTokenSource();
        StudyBusy.IsActive = true;
        StudyNote.Text = "";
        StudyList.Items.Clear();
        try
        {
            _studies = await Client.StudiesByAsync(username, cts.Token);
            if (cts.IsCancellationRequested) return;
            foreach (var s in _studies)
            {
                var item = new ListViewItem { Tag = s.Id };
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = s.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis });
                if (s.Updated is DateTimeOffset u)
                    panel.Children.Add(new TextBlock { Text = "Updated " + u.ToLocalTime().ToString("d MMM yyyy"), FontSize = 11, Opacity = 0.6 });
                item.Content = panel;
                StudyList.Items.Add(item);
            }
            bool mine = string.Equals(username, AccountService.Current.Account?.Username, StringComparison.OrdinalIgnoreCase);
            StudyNote.Text = _studies.Count == 0
                ? (!mine ? $"{username} has no public studies."
                    : AccountService.Current.HasScope("study:read") ? "You have no studies yet. Create them on lichess.org."
                    : "You have no public studies. To see your private ones too, sign out and sign in again in Settings.")
                : "";
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (!cts.IsCancellationRequested)
                StudyNote.Text = ex.StatusCode == 404 ? $"There's no player called {username}." : "Couldn't load studies: " + ex.ShortMessage;
        }
        finally
        {
            if (_load == cts) StudyBusy.IsActive = false;
        }
    }

    private async void OnStudyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StudyList.SelectedItem is not ListViewItem { Tag: string id }) return;
        _studyId = id;
        StudyBusy.IsActive = true;
        Message.IsOpen = false;
        try
        {
            string pgn = await Client.StudyPgnAsync(id);
            if (_studyId != id) return;
            _chapters.Clear();
            foreach (string chapter in Pgn.SplitGames(pgn))
            {
                try
                {
                    var game = Pgn.Parse(chapter);
                    string name = ChapterName(game);
                    _chapters.Add((name, game, game.Headers.GetValueOrDefault("ChapterURL") ?? game.Headers.GetValueOrDefault("Site")));
                }
                catch (Exception ex) when (ex is FormatException or NotSupportedException or InvalidOperationException)
                {
                    // A chapter in a variant this app doesn't play: leave it out.
                }
            }
            ChapterList.Items.Clear();
            foreach (var (name, _, _) in _chapters) ChapterList.Items.Add(new ListViewItem { Content = name });
            ChaptersHeader.Text = $"Chapters ({_chapters.Count})";
            Grid.SetRowSpan(StudyPanel, 1); // make room for the chapters below
            ChaptersHeader.Visibility = Visibility.Visible;
            ChapterList.Visibility = Visibility.Visible;
            if (_chapters.Count > 0) ChapterList.SelectedIndex = 0;
            else Show("This study has no chapters this app can show (only standard chess and Chess960).", InfoBarSeverity.Warning);
        }
        catch (LichessException ex)
        {
            Show(ex.StatusCode is 401 or 403 or 404 ? "This study is private." : "Couldn't load the study: " + ex.ShortMessage, InfoBarSeverity.Error);
        }
        finally
        {
            StudyBusy.IsActive = false;
        }
    }

    /// <summary>A chapter's name: Lichess writes "Study name: Chapter name" in the Event tag.</summary>
    private static string ChapterName(Game game)
    {
        if (game.Headers.GetValueOrDefault("ChapterName") is { Length: > 0 } chapter) return chapter;
        string evt = game.Headers.GetValueOrDefault("Event") ?? "";
        int colon = evt.IndexOf(": ", StringComparison.Ordinal);
        if (colon >= 0 && colon + 2 < evt.Length) return evt[(colon + 2)..];
        string? white = game.Headers.GetValueOrDefault("White"), black = game.Headers.GetValueOrDefault("Black");
        if (white is { Length: > 0 } and not "?" && black is { Length: > 0 } and not "?") return $"{white} – {black}";
        return evt.Length > 0 ? evt : "Chapter";
    }

    private void OnChapterChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = ChapterList.SelectedIndex;
        if (index < 0 || index >= _chapters.Count) return;
        var (name, game, _) = _chapters[index];
        _game = game;
        _ply = 0;
        ChapterTitle.Text = name;
        var info = new List<string>();
        if (game.Headers.GetValueOrDefault("Orientation") is "black") Board.Orientation = ChessColor.Black;
        else Board.Orientation = ChessColor.White;
        string? white = game.Headers.GetValueOrDefault("White"), black = game.Headers.GetValueOrDefault("Black");
        if (white is { Length: > 0 } and not "?" || black is { Length: > 0 } and not "?") info.Add($"{white ?? "?"} – {black ?? "?"}");
        if (game.Headers.GetValueOrDefault("Annotator") is { Length: > 0 } annotator) info.Add("By " + annotator);
        info.Add(game.PlyCount == 0 ? "No moves" : $"{(game.PlyCount + 1) / 2} moves");
        int comments = game.Comments.Count;
        if (comments > 0) info.Add($"{comments} {(comments == 1 ? "comment" : "comments")}");
        ChapterInfo.Text = string.Join(" · ", info);
        AnalyseButton.IsEnabled = true;
        SiteButton.IsEnabled = true;
        Refresh(animate: false);
    }

    // ------------------------------------------------------------------ board

    private void GoTo(int ply)
    {
        if (_game is null) return;
        ply = Math.Clamp(ply, 0, _game.PlyCount);
        if (ply == _ply) return;
        bool forward = ply == _ply + 1;
        _ply = ply;
        Refresh(forward);
    }

    private void Refresh(bool animate)
    {
        if (_game is not Game game) return;
        Board.SetPosition(game.Positions[_ply], _ply > 0 ? game.Moves[_ply - 1] : null, animate);
        Moves.Show(game, _ply);
        string? comment = game.Comments.GetValueOrDefault(_ply);
        CommentText.Text = comment ?? "";
        CommentCard.Visibility = comment is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnBoardHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        double size = Math.Max(200, Math.Floor(Math.Min(BoardHost.ActualWidth, BoardHost.ActualHeight)));
        Board.Width = size;
        Board.Height = size;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox || _game is null) return;
        switch (e.Key)
        {
            case VirtualKey.Left: GoTo(_ply - 1); break;
            case VirtualKey.Right: GoTo(_ply + 1); break;
            case VirtualKey.Home or VirtualKey.Up: GoTo(0); break;
            case VirtualKey.End or VirtualKey.Down: GoTo(_game.PlyCount); break;
            case VirtualKey.F: Board.Flip(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnFirst(object sender, RoutedEventArgs e) => GoTo(0);
    private void OnPrevious(object sender, RoutedEventArgs e) => GoTo(_ply - 1);
    private void OnNext(object sender, RoutedEventArgs e) => GoTo(_ply + 1);
    private void OnLast(object sender, RoutedEventArgs e) => GoTo(_game?.PlyCount ?? 0);
    private void OnFlip(object sender, RoutedEventArgs e) => Board.Flip();

    private void OnAnalyse(object sender, RoutedEventArgs e)
    {
        if (_game is null) return;
        // A copy, so moves played in Analysis don't change the chapter here.
        var copy = Pgn.Parse(_game.ToPgn());
        App.MainWindow?.OpenAnalysis(new AnalysisRequest(copy, Board.Orientation, ChapterTitle.Text, AtEnd: false));
    }

    private async void OnOpenOnLichess(object sender, RoutedEventArgs e)
    {
        int index = ChapterList.SelectedIndex;
        string? url = index >= 0 && index < _chapters.Count ? _chapters[index].ChapterUrl : null;
        url ??= _studyId is string id ? $"https://lichess.org/study/{id}" : null;
        if (url is not null && url.StartsWith("https://lichess.org/", StringComparison.Ordinal)) await Launcher.LaunchUriAsync(new Uri(url));
    }

    private void Show(string text, InfoBarSeverity severity)
    {
        Message.Message = text;
        Message.Severity = severity;
        Message.IsOpen = true;
    }
}
