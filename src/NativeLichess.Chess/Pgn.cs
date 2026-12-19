using System.Text;
using System.Text.RegularExpressions;

namespace NativeLichess.Chess;

public static partial class Pgn
{
    private static readonly string[] SevenTagRoster = ["Event", "Site", "Date", "Round", "White", "Black", "Result"];

    [GeneratedRegex(@"^\[\s*([A-Za-z0-9_]+)\s+""((?:[^""\\]|\\.)*)""\s*\]")]
    private static partial Regex HeaderPattern();

    [GeneratedRegex(@"^\d+\.+")]
    private static partial Regex MoveNumberPrefix();

    /// <summary>
    /// Splits a PGN file into its games: a new game starts at a tag line that follows moves.
    /// Blank or whitespace-only text gives no games.
    /// </summary>
    public static List<string> SplitGames(string pgn)
    {
        ArgumentNullException.ThrowIfNull(pgn);
        var games = new List<string>();
        var current = new StringBuilder();
        bool hasMoves = false;
        foreach (string rawLine in pgn.Replace("\r", "").Split('\n'))
        {
            string line = rawLine.Trim();
            bool tag = HeaderPattern().IsMatch(line);
            if (tag && hasMoves)
            {
                games.Add(current.ToString().Trim());
                current.Clear();
                hasMoves = false;
            }
            if (line.Length > 0 && !tag && !line.StartsWith('%')) hasMoves = true;
            current.Append(rawLine).Append('\n');
        }
        if (current.ToString().Trim() is { Length: > 0 } last) games.Add(last);
        return games;
    }

    /// <summary>A short "White – Black (Date)" description of a game's tags, for picking one game from a file.</summary>
    public static string Describe(string gamePgn)
    {
        string Tag(string name)
        {
            var m = Regex.Match(gamePgn, $@"\[\s*{name}\s+""([^""]*)""");
            return m.Success && m.Groups[1].Value is { Length: > 0 } v && v != "?" && !v.StartsWith("????", StringComparison.Ordinal) ? v : "";
        }
        string white = Tag("White"), black = Tag("Black"), date = Tag("Date"), evt = Tag("Event");
        string players = white.Length + black.Length > 0 ? $"{(white.Length > 0 ? white : "?")} – {(black.Length > 0 ? black : "?")}" : "Game";
        var extra = new[] { evt, date.Replace(".??", "") }.Where(s => s.Length > 0).ToList();
        return extra.Count > 0 ? $"{players} ({string.Join(", ", extra)})" : players;
    }

    /// <summary>
    /// Parses the main line of a single-game PGN. Comments, NAGs and variations are skipped.
    /// Supports standard chess and Chess960; other variants throw <see cref="NotSupportedException"/>.
    /// </summary>
    public static Game Parse(string pgn)
    {
        ArgumentNullException.ThrowIfNull(pgn);
        var headers = new List<KeyValuePair<string, string>>();
        var movetext = new StringBuilder();
        bool inMovetext = false;

        foreach (string rawLine in pgn.Replace("\r", "").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.StartsWith('%')) continue;
            // Tags, possibly several on one line (as when a PGN is pasted onto a single line).
            string rest = rawLine;
            while (!inMovetext && line.StartsWith('[') && HeaderPattern().Match(line) is { Success: true } m)
            {
                headers.Add(new(m.Groups[1].Value, m.Groups[2].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")));
                line = line[m.Length..].Trim();
                rest = line;
            }
            if (line.Length == 0) continue;
            inMovetext = true;
            movetext.Append(rest).Append('\n');
        }

        string? variant = headers.Find(h => h.Key.Equals("Variant", StringComparison.OrdinalIgnoreCase)).Value;
        bool chess960 = false;
        if (!string.IsNullOrEmpty(variant))
        {
            string v = variant.Replace(" ", "").ToLowerInvariant();
            if (v is "chess960" or "fischerandom" or "fischerrandom" or "960") chess960 = true;
            else if (v is not ("standard" or "fromposition" or "fromposition:" ))
                throw new NotSupportedException($"The {variant} variant is not supported.");
        }

        string? fen = headers.Find(h => h.Key.Equals("FEN", StringComparison.OrdinalIgnoreCase)).Value;
        var start = string.IsNullOrWhiteSpace(fen)
            ? (chess960 ? throw new FormatException("A Chess960 PGN needs a FEN header.") : Position.Initial)
            : Position.FromFen(fen, chess960);

        var game = new Game(start);
        foreach (var (key, value) in headers) game.Headers[key] = value;

        foreach (string token in Tokenize(movetext.ToString()))
        {
            if (token[0] == CommentMark)
            {
                string comment = CleanComment(token[1..]);
                if (comment.Length > 0)
                    game.Comments[game.PlyCount] = game.Comments.TryGetValue(game.PlyCount, out var earlier) ? earlier + " " + comment : comment;
                continue;
            }
            string t = MoveNumberPrefix().Replace(token, "");
            if (t.Length == 0) continue;
            if (t is "1-0" or "0-1" or "1/2-1/2" or "½-½" or "*")
            {
                game.Headers.TryAdd("Result", t == "½-½" ? "1/2-1/2" : t);
                break;
            }
            if (t is "--" or "Z0" or "null")
                throw new NotSupportedException("Null moves are not supported.");
            if (!game.TryPlaySan(t))
                throw new FormatException($"Illegal or ambiguous move '{t}' at ply {game.PlyCount + 1}.");
        }
        return game;
    }

    private const char CommentMark = '\u0001';

    [GeneratedRegex(@"\[%[^\]]*\]")]
    private static partial Regex CommandPattern();

    /// <summary>A comment without [%clk …]-style commands and with its whitespace tidied.</summary>
    private static string CleanComment(string comment) =>
        Regex.Replace(CommandPattern().Replace(comment, " "), @"\s+", " ").Trim();

    /// <summary>
    /// Splits movetext into move tokens, dropping variations and NAGs. Main-line comments come
    /// through as tokens starting with <see cref="CommentMark"/>.
    /// </summary>
    private static IEnumerable<string> Tokenize(string text)
    {
        var token = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '{')
            {
                int end = text.IndexOf('}', i + 1);
                string comment = end < 0 ? text[(i + 1)..] : text[(i + 1)..end];
                i = end < 0 ? text.Length : end;
                if (depth == 0)
                {
                    if (token.Length > 0) { yield return token.ToString(); token.Clear(); }
                    yield return CommentMark + comment;
                }
                continue;
            }
            else if (c == ';')
            {
                int end = text.IndexOf('\n', i + 1);
                i = end < 0 ? text.Length : end;
                c = ' ';
            }
            else if (c == '(')
            {
                depth++;
                c = ' ';
            }
            else if (c == ')')
            {
                if (depth > 0) depth--;
                c = ' ';
            }
            else if (c == '$' && depth == 0)
            {
                while (i + 1 < text.Length && char.IsDigit(text[i + 1])) i++;
                c = ' ';
            }

            if (depth > 0 || char.IsWhiteSpace(c))
            {
                if (token.Length > 0) { yield return token.ToString(); token.Clear(); }
                continue;
            }
            token.Append(c);
        }
        if (token.Length > 0) yield return token.ToString();
    }

    /// <summary>Writes a game as PGN with the Seven Tag Roster first.</summary>
    public static string Write(Game game)
    {
        var sb = new StringBuilder();
        var headers = new Dictionary<string, string>(game.Headers, StringComparer.OrdinalIgnoreCase);
        if (!headers.ContainsKey("Result")) headers["Result"] = game.RulesResult;

        bool customStart = game.StartPosition.ToFen() != Position.StartFen;
        if (customStart)
        {
            headers.TryAdd("SetUp", "1");
            headers["FEN"] = game.StartPosition.ToFen();
        }
        if (game.StartPosition.IsChess960) headers.TryAdd("Variant", "Chess960");

        foreach (string tag in SevenTagRoster)
            AppendHeader(sb, tag, headers.TryGetValue(tag, out var v) ? v : "?");
        foreach (var (key, value) in headers)
            if (Array.IndexOf(SevenTagRoster, key) < 0) AppendHeader(sb, key, value);
        sb.Append('\n');

        var line = new StringBuilder();
        void Emit(string word)
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > 80)
            {
                sb.Append(line).Append('\n');
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }

        // A comment goes in braces, word by word so long ones wrap; "}" can't appear inside one.
        void EmitComment(int ply)
        {
            if (!game.Comments.TryGetValue(ply, out var comment) || comment.Length == 0) return;
            var words = comment.Replace('}', ')').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int w = 0; w < words.Length; w++)
                Emit((w == 0 ? "{" : "") + words[w] + (w == words.Length - 1 ? "}" : ""));
        }

        int moveNumber = game.StartPosition.FullmoveNumber;
        bool white = game.StartPosition.SideToMove == Color.White;
        EmitComment(0);
        bool afterComment = game.Comments.ContainsKey(0);
        for (int i = 0; i < game.SanMoves.Count; i++)
        {
            if (white) Emit($"{moveNumber}. {game.SanMoves[i]}");
            else if (i == 0 || afterComment) Emit($"{moveNumber}... {game.SanMoves[i]}");
            else Emit(game.SanMoves[i]);
            EmitComment(i + 1);
            afterComment = game.Comments.ContainsKey(i + 1);
            if (!white) moveNumber++;
            white = !white;
        }
        Emit(headers["Result"]);
        sb.Append(line).Append('\n');
        return sb.ToString();
    }

    private static void AppendHeader(StringBuilder sb, string key, string value) =>
        sb.Append('[').Append(key).Append(" \"").Append(value.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\"]\n");
}
