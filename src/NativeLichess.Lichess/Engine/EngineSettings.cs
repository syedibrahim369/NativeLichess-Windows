namespace NativeLichess.Lichess.Engine;

/// <summary>
/// The choices for live analysis and how stored settings turn into search options. A stored depth of 0
/// means unlimited (search until stopped); stored threads of 0 mean the default for this computer.
/// </summary>
public static class EngineSettings
{
    public const int MinLines = 1;
    public const int MaxLines = 5;
    public const int DefaultLines = 3;
    public const int DefaultDepth = 24;
    public const int Unlimited = 0;

    /// <summary>The depths offered in Settings; <see cref="Unlimited"/> last.</summary>
    public static IReadOnlyList<int> DepthChoices { get; } = [16, 20, 24, 30, Unlimited];

    /// <summary>Half the processor's cores, at most 8: fast, while leaving room for the rest of the computer.</summary>
    public static int DefaultThreads(int processors) => Math.Clamp(processors / 2, 1, 8);

    /// <summary>"24", or "Unlimited".</summary>
    public static string DepthLabel(int depth) => depth <= 0 ? "Unlimited" : depth.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The search options for the stored settings, clamped to what makes sense on this computer.</summary>
    public static LiveAnalysisOptions Options(int lines, int depth, int threads, int processors)
    {
        processors = Math.Max(1, processors);
        return new LiveAnalysisOptions(
            Lines: Math.Clamp(lines, MinLines, MaxLines),
            Depth: depth <= 0 ? null : Math.Clamp(depth, 1, 99),
            Threads: threads <= 0 ? DefaultThreads(processors) : Math.Clamp(threads, 1, processors));
    }
}
