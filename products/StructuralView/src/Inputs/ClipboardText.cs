using System.Text;

namespace Immutive.StructuralView.Inputs;

internal static class ClipboardText
{
    private static bool Unsafe(string s)
    {
        var rest = s.AsSpan().TrimStart();
        return s.StartsWith('\'') || s.StartsWith('\t') || s.StartsWith('\r') || s.StartsWith('\n') ||
            (!rest.IsEmpty && rest[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠');
    }

    // Signed values can require protection too, e.g. a comma decimal or a
    // custom positive sign. Keep the export and import predicates identical.
    private static bool NeedsEscape(string s, bool protect) =>
        Unsafe(s) && (protect || !s.StartsWith('-') ||
            !decimal.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _));

    internal static string Unescape(string s, bool isText)
    {
        if (!s.StartsWith('\'')) return s;
        string rest = s[1..];
        return NeedsEscape(rest, isText) ? rest : s;
    }

    internal static string Encode(string s, bool protect)
    {
        if (NeedsEscape(s, protect)) s = "'" + s;
        return s.Length == 0 || s.IndexOfAny(['\t', '\r', '\n', '"']) >= 0
            ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    internal static List<List<string>>? Decode(string text, int height, int width)
    {
        var result = new List<List<string>>();
        var row = new List<string>();
        int i = 0;
        while (true)
        {
            if (result.Count >= height || row.Count >= width) return null;
            var value = new StringBuilder();
            if (i < text.Length && text[i] == '"')
            {
                i++;
                while (true)
                {
                    if (i == text.Length) return null;
                    var c = text[i++];
                    if (c != '"') { value.Append(c); continue; }
                    if (i == text.Length || text[i] != '"') break;
                    value.Append('"');
                    i++;
                }
                if (i < text.Length && text[i] is not ('\t' or '\r' or '\n')) return null;
            }
            else
            {
                while (i < text.Length && text[i] is not ('\t' or '\r' or '\n')) value.Append(text[i++]);
            }
            row.Add(value.ToString());
            if (i < text.Length && text[i] == '\t') { i++; continue; }
            result.Add(row);
            if (i == text.Length) return result;
            if (text[i++] == '\r' && i < text.Length && text[i] == '\n') i++;
            if (i == text.Length) return result;
            row = new();
        }
    }
}
