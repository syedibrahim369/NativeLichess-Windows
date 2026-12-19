using NativeLichess.Lichess.Updates;

namespace NativeLichess.Services;

/// <summary>Checks GitHub for a newer release: on request, and at most once a day at startup.</summary>
public static class Updates
{
    /// <summary>The newer release found by the last check, if any.</summary>
    public static GitHubRelease? Available { get; private set; }

    public static event EventHandler? Changed;

    public static Version Current
    {
        get
        {
            var v = typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>Checks now. Returns a sentence for the user; throws nothing.</summary>
    public static async Task<string> CheckAsync()
    {
        try
        {
            var latest = await UpdateChecker.LatestAsync();
            AppSettings.Current.LastUpdateCheck = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Available = latest is not null && UpdateChecker.IsNewer(latest, Current) ? latest : null;
            Changed?.Invoke(null, EventArgs.Empty);
            if (latest is null) return "No releases have been published yet.";
            return Available is not null
                ? $"Version {Available.Version} is available (you have {Current})."
                : $"You have the latest version ({Current}).";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return "Couldn't check for updates. Check your internet connection and try again.";
        }
    }

    /// <summary>The startup check: only when it's on and the last one was more than a day ago.</summary>
    public static async Task CheckDailyAsync()
    {
        if (!AppSettings.Current.CheckForUpdates) return;
        long last = AppSettings.Current.LastUpdateCheck;
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - last < 24 * 3600) return;
        await CheckAsync();
    }
}
