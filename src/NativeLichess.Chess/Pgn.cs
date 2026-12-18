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

    /// <summary>Splits movetext into move tokens, dropping comments, variations and NAGs.</summary>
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
                i = end < 0 ? text.Length : end;
                c = ' ';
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

        int moveNumber = game.StartPosition.FullmoveNumber;
        bool white = game.StartPosition.SideToMove == Color.White;
        for (int i = 0; i < game.SanMoves.Count; i++)
        {
            if (white) Emit($"{moveNumber}. {game.SanMoves[i]}");
            else if (i == 0) Emit($"{moveNumber}... {game.SanMoves[i]}");
            else Emit(game.SanMoves[i]);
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
