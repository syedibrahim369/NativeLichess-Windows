using NativeLichess.Lichess.Engine;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class EngineSettingsTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    [InlineData(12, 6)]
    [InlineData(16, 8)]
    [InlineData(64, 8)]
    public void DefaultThreadsAreHalfTheCoresUpToEight(int processors, int expected) =>
        Assert.Equal(expected, EngineSettings.DefaultThreads(processors));

    [Fact]
    public void StoredSettingsBecomeSearchOptions()
    {
        // The defaults: three lines, depth 24, half the cores.
        Assert.Equal(new LiveAnalysisOptions(3, 24, 6), EngineSettings.Options(EngineSettings.DefaultLines, EngineSettings.DefaultDepth, 0, 12));
        // Unlimited depth searches until stopped.
        Assert.Null(EngineSettings.Options(3, EngineSettings.Unlimited, 0, 12).Depth);
        // Out-of-range values are clamped: lines 1–5, threads up to the processor count.
        Assert.Equal(new LiveAnalysisOptions(5, 30, 12), EngineSettings.Options(9, 30, 40, 12));
        Assert.Equal(new LiveAnalysisOptions(1, 16, 1), EngineSettings.Options(0, 16, 1, 12));
        Assert.Equal(1, EngineSettings.Options(3, 24, 0, 0).Threads);
    }

    [Fact]
    public void DepthChoicesEndWithUnlimited()
    {
        Assert.Equal([16, 20, 24, 30, 0], EngineSettings.DepthChoices);
        Assert.Equal("Unlimited", EngineSettings.DepthLabel(EngineSettings.Unlimited));
        Assert.Equal("24", EngineSettings.DepthLabel(24));
    }
}
