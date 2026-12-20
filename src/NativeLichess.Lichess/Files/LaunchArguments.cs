using System.Text;

namespace NativeLichess.Lichess.Files;

/// <summary>Reads the file to open from the app's command line ("NativeLichess.exe game.pgn").</summary>
public static class LaunchArguments
{
    /// <summary>
    /// The first argument that is an existing file (not the app itself), or null. Explorer passes the file
    /// as "%1"; switches such as "--foo" are skipped.
    /// </summary>
    public static string? FilePath(IEnumerable<string> args, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        foreach (string raw in args)
        {
            string arg = raw.Trim().Trim('"');
            if (arg.Length == 0 || arg.StartsWith('-')) continue;
            if (arg.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue; // the app's own path
            if (fileExists(arg)) return arg;
        }
        return null;
    }

    /// <summary>The file to open from a whole command line, as a redirected launch passes it on.</summary>
    public static string? FilePath(string commandLine, Func<string, bool>? fileExists = null) =>
        FilePath(Split(commandLine), fileExists);

    /// <summary>
    /// Splits a command line the way Windows programs read it: spaces separate arguments, double quotes
    /// group them, and backslashes only matter right before a quote.
    /// </summary>
    public static IReadOnlyList<string> Split(string commandLine)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < commandLine.Length; i++)
        {
            char c = commandLine[i];
            if (c == '\\')
            {
                int slashes = 0;
                while (i < commandLine.Length && commandLine[i] == '\\') { slashes++; i++; }
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    current.Append('\\', slashes / 2);
                    if (slashes % 2 == 1) current.Append('"');
                    else quoted = !quoted;
                }
                else
                {
                    current.Append('\\', slashes);
                    i--;
                }
                any = true;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any) args.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }
        if (any) args.Add(current.ToString());
        return args;
    }
}
