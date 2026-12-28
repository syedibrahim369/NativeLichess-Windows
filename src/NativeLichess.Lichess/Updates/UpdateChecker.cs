using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NativeLichess.Lichess.Updates;

public sealed record ReleaseAsset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("browser_download_url")] string DownloadUrl,
    [property: JsonPropertyName("size")] long Size);

/// <summary>A GitHub release, as /repos/{owner}/{repo}/releases/latest returns it.</summary>
public sealed record GitHubRelease(
    [property: JsonPropertyName("tag_name")] string TagName,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("html_url")] string HtmlUrl,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("draft")] bool Draft,
    [property: JsonPropertyName("prerelease")] bool Prerelease,
    [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt,
    [property: JsonPropertyName("assets")] List<ReleaseAsset>? Assets)
{
    public Version? Version => UpdateChecker.ParseTag(TagName);
}

/// <summary>
/// Looks for a newer release of the app on GitHub. Only the public releases API is called, with the
/// app's name as the user agent; nothing about the user is sent.
/// </summary>
public static class UpdateChecker
{
    public const string Repository = "syedibrahim369/NativeLichess-Windows";

    public static Uri ReleasesPage => new($"https://github.com/{Repository}/releases");

    /// <summary>"v1.2.3", "1.2", "v0.3.0-beta" → the version (pre-release suffixes are ignored); null if unreadable.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string t = tag.Trim().TrimStart('v', 'V');
        int dash = t.IndexOfAny(['-', '+', ' ']);
        if (dash >= 0) t = t[..dash];
        if (!Version.TryParse(t.Contains('.') ? t : t + ".0", out var v)) return null;
        // Normalise to three parts so 1.2 and 1.2.0 compare equal.
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Whether <paramref name="release"/> is a newer, published version than <paramref name="current"/>.</summary>
    public static bool IsNewer(GitHubRelease release, Version current)
    {
        if (release.Draft || release.Prerelease || release.Version is not Version v) return false;
        var c = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        return v > c;
    }

    /// <summary>The latest release, or null when none has been published (or the repository isn't public).</summary>
    public static async Task<GitHubRelease?> LatestAsync(HttpClient? http = null, CancellationToken ct = default)
    {
        bool own = http is null;
        http ??= new HttpClient(LichessClient.CreateHandler()) { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
            request.Headers.UserAgent.ParseAdd(LichessClient.UserAgent.Replace(" (Windows; WinUI 3)", ""));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, cancellationToken: ct).ConfigureAwait(false);
        }
        finally
        {
            if (own) http.Dispose();
        }
    }

    /// <summary>The installer for this machine (win-x64 or win-arm64) among a release's files, if there is one.</summary>
    public static ReleaseAsset? AssetFor(GitHubRelease release, string runtime) =>
        release.Assets?.FirstOrDefault(a => a.Name.Contains(runtime, StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
}
