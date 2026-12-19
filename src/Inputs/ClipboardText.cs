using System.Text;

namespace Immutive.StructuralView.Inputs;

internal static class ClipboardText
{
    internal static bool Unsafe(string s)
    {
        var rest = s.AsSpan().TrimStart();
        return s.StartsWith('\'') || s.StartsWith('\t') || s.StartsWith('\r') || s.StartsWith('\n') ||
            (!rest.IsEmpty && rest[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠');
    }

    internal static string Encode(string s, bool protect)
    {
        // Only a valid numeric negative may start with a formula prefix without protection.
        if (Unsafe(s) && (protect || !s.StartsWith('-') ||
            !decimal.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _))) s = "'" + s;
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
