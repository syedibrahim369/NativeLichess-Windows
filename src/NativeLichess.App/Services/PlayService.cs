using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;

namespace NativeLichess.Services;

/// <summary>
/// Everything about playing that outlives a page: the account's event stream (games starting,
/// challenges), incoming and outgoing challenges, the lobby seek, the lobby's chosen settings, and
/// which games against people are running (engine help is off while any is).
/// Lives on the UI thread: awaits resume there, so the UI can bind to it directly.
/// </summary>
public sealed class PlayService : INotifyPropertyChanged
{
    public static readonly string[] AiClocks = ["3+2", "5+3", "10+0", "10+5", "15+10", "30+0", "Unlimited"];
    public static readonly string[] ChallengeClocks = ["1+0", "3+0", "3+2", "5+0", "5+3", "10+0", "10+5", "15+10", "30+0", "1 day", "3 days", "Unlimited"];
    public static readonly (int Minutes, int Increment)[] SeekPresets = [(10, 0), (10, 5), (15, 10), (30, 0), (30, 20)];
    public static readonly string[] Colors = ["white", "random", "black"];

    private readonly HashSet<string> _liveHumanGames = [];
    private readonly HashSet<string> _knownGames = [];
    private CancellationTokenSource? _events;
    private CancellationTokenSource? _seek;
    private string? _signedInAs;

    public static PlayService Current { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>A game started that the user should see (raised once per game).</summary>
    public event EventHandler<string>? GameStarted;

    private static LichessClient Client => AccountService.Current.Client;

    public ObservableCollection<Challenge> Incoming { get; } = [];

    public ObservableCollection<Challenge> Outgoing { get; } = [];

    /// <summary>A one-line message for the lobby ("Challenge sent…", "Bob declined…").</summary>
    public string? Notice { get; set => Set(ref field, value); }

    /// <summary>The game the Play section shows, or null for the lobby.</summary>
    public string? ActiveGameId { get; set => Set(ref field, value); }

    /// <summary>True while a real-time game against a person is running: no engine help then.</summary>
    public bool EngineLocked => _liveHumanGames.Count > 0;

    // Lobby choices, kept while the app runs.
    public string Variant { get; set; } = "standard";
    public int LobbyTab { get; set; }
    public int AiLevel { get; set; } = 3;
    public string AiColor { get; set; } = "random";
    public string AiClock { get; set; } = "10+0";
    public bool SeekRated { get; set; }
    public string FriendName { get; set; } = "";
    public string ChallengeClock { get; set; } = "10+0";
    public string ChallengeColor { get; set; } = "random";
    public bool ChallengeRated { get; set; }

    public bool IsSeeking { get; private set => Set(ref field, value); }

    public string? SeekLabel { get; private set => Set(ref field, value); }

    public string? LobbyError { get; set => Set(ref field, value); }

    /// <summary>Starts listening once signed in, and stops on sign-out.</summary>
    public void Initialize()
    {
        AccountService.Current.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountService.Account)) OnAccountChanged();
        };
        OnAccountChanged();
    }

    private void OnAccountChanged()
    {
        string? id = AccountService.Current.Account?.Id;
        if (id == _signedInAs) return;
        _signedInAs = id;

        _events?.Cancel();
        _events = null;
        CancelSeek();
        Incoming.Clear();
        Outgoing.Clear();
        _liveHumanGames.Clear();
        _knownGames.Clear();
        Notice = null;
        ActiveGameId = null;
        OnPropertyChanged(nameof(EngineLocked));

        if (id is null) return;
        _events = new CancellationTokenSource();
        _ = RunEventsAsync(id, _events.Token);
    }

    // ------------------------------------------------------------------ event stream

    private async Task RunEventsAsync(string myId, CancellationToken ct)
    {
        try
        {
            var list = await Client.ChallengesAsync(ct);
            Replace(Incoming, list.In);
            Replace(Outgoing, list.Out);
        }
        catch (LichessException)
        {
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var game in await Client.NowPlayingAsync(ct))
                {
                    _knownGames.Add(game.GameId);
                    if (game.Opponent?.Ai is null && game.Speed != "correspondence") _liveHumanGames.Add(game.GameId);
                }
                OnPropertyChanged(nameof(EngineLocked));

                await foreach (string line in Client.EventStreamAsync(ct))
                {
                    StreamEvent? e;
                    try { e = JsonSerializer.Deserialize<StreamEvent>(line, JsonOptions); }
                    catch (JsonException) { continue; }
                    if (e is not null) Handle(e, myId.ToLowerInvariant());
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (LichessException ex) when (ex.StatusCode is 401 or 403)
            {
                // Retrying can't help; signing in again restarts the stream.
                return;
            }
            catch (LichessException)
            {
            }

            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private void Handle(StreamEvent e, string myId)
    {
        switch (e.Type)
        {
            case "gameStart":
            {
                if (e.Game?.AnyId is not string id) return;
                if (e.Game.Opponent?.Ai is null && e.Game.Speed != "correspondence")
                {
                    _liveHumanGames.Add(id);
                    OnPropertyChanged(nameof(EngineLocked));
                }
                if (!_knownGames.Add(id)) return; // already running when we connected
                RemoveById(Incoming, id);
                RemoveById(Outgoing, id);
                CancelSeek();
                Notice = null;
                GameStarted?.Invoke(this, id);
                string opponent = e.Game.Opponent?.Ai is int ai ? $"Stockfish level {ai}" : e.Game.Opponent?.Username ?? "your opponent";
                Notifier.Show("Game started", $"You're playing {opponent}.");
                break;
            }
            case "gameFinish":
                if (e.Game?.AnyId is string finished && _liveHumanGames.Remove(finished)) OnPropertyChanged(nameof(EngineLocked));
                break;

            case "challenge":
            {
                if (e.Challenge is not { } c) return;
                if (c.DestUser?.Id.ToLowerInvariant() == myId)
                {
                    if (Incoming.Any(x => x.Id == c.Id)) return;
                    Incoming.Add(c);
                    Notifier.Show($"{c.Challenger?.DisplayName ?? "Someone"} challenges you", c.Summary);
                }
                else if (c.Challenger?.Id.ToLowerInvariant() == myId && !Outgoing.Any(x => x.Id == c.Id))
                {
                    Outgoing.Add(c);
                }
                break;
            }
            case "challengeCanceled":
                if (e.Challenge is { } canceled)
                {
                    RemoveById(Incoming, canceled.Id);
                    RemoveById(Outgoing, canceled.Id);
                }
                break;

            case "challengeDeclined":
                if (e.Challenge is { } declined)
                {
                    RemoveById(Outgoing, declined.Id);
                    string reason = string.IsNullOrEmpty(declined.DeclineReason) ? "." : $": “{declined.DeclineReason}”";
                    Notice = $"{declined.DestUser?.DisplayName ?? "They"} declined your challenge{reason}";
                }
                break;
        }
    }

    /// <summary>The game page reports whether its game is a running game against a person.</summary>
    public void ReportGame(string gameId, bool liveAgainstHuman)
    {
        bool changed = liveAgainstHuman ? _liveHumanGames.Add(gameId) : _liveHumanGames.Remove(gameId);
        if (changed) OnPropertyChanged(nameof(EngineLocked));
    }

    // ------------------------------------------------------------------ starting games

    public static ChallengeClock ParseClock(string label)
    {
        if (label.EndsWith("day", StringComparison.Ordinal) || label.EndsWith("days", StringComparison.Ordinal))
            return Lichess.Models.ChallengeClock.Correspondence(int.Parse(label.Split(' ')[0]));
        string[] parts = label.Split('+');
        return parts.Length == 2 && int.TryParse(parts[0], out int minutes) && int.TryParse(parts[1], out int increment)
            ? Lichess.Models.ChallengeClock.Minutes(minutes, increment)
            : Lichess.Models.ChallengeClock.Unlimited;
    }

    /// <summary>Starts a game against Lichess's Stockfish; returns the game id, or null with LobbyError set.</summary>
    public async Task<string?> StartAiGameAsync()
    {
        LobbyError = null;
        try
        {
            string id = await Client.ChallengeAiAsync(AiLevel, AiColor, ParseClock(AiClock), Variant);
            _knownGames.Add(id);
            return id;
        }
        catch (LichessException ex)
        {
            LobbyError = ex.Message;
            return null;
        }
    }

    /// <summary>Seeks an opponent in the lobby until someone accepts (the game arrives as a gameStart) or it is cancelled.</summary>
    public async void Seek(int minutes, int increment)
    {
        CancelSeek();
        LobbyError = null;
        var cts = new CancellationTokenSource();
        _seek = cts;
        IsSeeking = true;
        SeekLabel = $"{minutes}+{increment}";
        try
        {
            await foreach (var _ in Client.SeekAsync(minutes, increment, SeekRated, Variant, cts.Token)) { }
        }
        catch (OperationCanceledException)
        {
        }
        catch (LichessException ex)
        {
            if (_seek == cts) LobbyError = ex.Message;
        }
        if (_seek == cts)
        {
            _seek = null;
            IsSeeking = false;
            SeekLabel = null;
        }
        cts.Dispose();
    }

    public void CancelSeek()
    {
        var cts = _seek;
        _seek = null;
        IsSeeking = false;
        SeekLabel = null;
        try { cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // ------------------------------------------------------------------ challenges

    public async Task SendChallengeAsync(string username)
    {
        username = username.Trim();
        if (username.Length == 0) return;
        try
        {
            var c = await Client.ChallengeAsync(username, ChallengeRated, ChallengeColor, ParseClock(ChallengeClock), Variant);
            if (!Outgoing.Any(x => x.Id == c.Id)) Outgoing.Add(c);
            Notice = $"Challenge sent to {c.DestUser?.DisplayName ?? username}. Waiting for them to accept…";
        }
        catch (LichessException ex)
        {
            Notice = ex.StatusCode == 404 ? $"There is no Lichess player called “{username}”." : ex.ShortMessage;
        }
    }

    public async Task AcceptAsync(Challenge c)
    {
        try
        {
            await Client.AcceptChallengeAsync(c.Id);
            RemoveById(Incoming, c.Id);
        }
        catch (LichessException ex)
        {
            Notice = ex.ShortMessage;
            if (ex.StatusCode == 404) RemoveById(Incoming, c.Id);
        }
    }

    public async Task DeclineAsync(Challenge c)
    {
        RemoveById(Incoming, c.Id);
        try { await Client.DeclineChallengeAsync(c.Id); }
        catch (LichessException) { }
    }

    public async Task CancelAsync(Challenge c)
    {
        RemoveById(Outgoing, c.Id);
        Notice = null;
        try { await Client.CancelChallengeAsync(c.Id); }
        catch (LichessException) { }
    }

    private static void Replace(ObservableCollection<Challenge> target, List<Challenge>? items)
    {
        target.Clear();
        foreach (var c in items ?? []) target.Add(c);
    }

    private static void RemoveById(ObservableCollection<Challenge> list, string id)
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Id == id) list.RemoveAt(i);
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(name);
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
