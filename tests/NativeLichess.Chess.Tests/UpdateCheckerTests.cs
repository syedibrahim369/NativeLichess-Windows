using NativeLichess.Lichess.Updates;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class UpdateCheckerTests
{
    private static GitHubRelease Release(string tag, bool draft = false, bool pre = false) =>
        new(tag, null, "https://github.com/x/y/releases/tag/" + tag, null, draft, pre, null,
            [new("NativeLichess-Setup-0.2.0-win-x64.exe", "https://example.invalid/a.exe", 1), new("NativeLichess-Setup-0.2.0-win-arm64.exe", "https://example.invalid/b.exe", 1)]);

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("v0.3.0-beta.1", "0.3.0")]
    [InlineData("V2", "2.0.0")]
    public void ReadsTags(string tag, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseTag(tag));

    [Fact]
    public void RejectsUnreadableTags()
    {
        Assert.Null(UpdateChecker.ParseTag("latest"));
        Assert.Null(UpdateChecker.ParseTag(""));
    }

    [Fact]
    public void OnlyNewerPublishedReleasesCount()
    {
        var current = new Version(0, 1, 0, 0);
        Assert.True(UpdateChecker.IsNewer(Release("v0.2.0"), current));
        Assert.False(UpdateChecker.IsNewer(Release("v0.1.0"), current));
        Assert.False(UpdateChecker.IsNewer(Release("0.1"), current));
        Assert.False(UpdateChecker.IsNewer(Release("v0.0.9"), current));
        Assert.False(UpdateChecker.IsNewer(Release("v0.2.0", draft: true), current));
        Assert.False(UpdateChecker.IsNewer(Release("v0.2.0", pre: true), current));
        Assert.Equal("NativeLichess-Setup-0.2.0-win-arm64.exe", UpdateChecker.AssetFor(Release("v0.2.0"), "win-arm64")!.Name);
    }

    [Fact]
    public async Task LiveLatestReleaseIsReadable()
    {
        if (Environment.GetEnvironmentVariable("NATIVELICHESS_NETWORK_TESTS") != "1") return;
        var latest = await UpdateChecker.LatestAsync(); // null until a release is published
        if (latest is not null) Assert.NotNull(latest.Version);
    }
}
