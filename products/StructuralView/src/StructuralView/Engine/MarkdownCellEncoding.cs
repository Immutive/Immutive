using System.Globalization;
using System.Text;

namespace Immutive.StructuralView.Engine;

// User-provided text is data, not Markdown syntax. Only the renderer may
// introduce markup such as status indicators or an explicit cell line break.
internal static class MarkdownCellEncoding
{
    internal static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder? result = null;
        int first = 0, last = text.Length - 1;
        while (first < text.Length && text[first] == ' ') first++;
        while (last >= first && text[last] == ' ') last--;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (!(ch is '&' or '<' or '>' or '|' or '\\' or '`' or '*' or '_' or '[' or ']' or '~' or '!' ||
                ch == ' ' && (i < first || i > last) || char.IsControl(ch))) continue;

            result ??= new StringBuilder(text.Length);
            result.Append(text, start, i - start);
            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                result.Append("<br>");
            }
            else
                result.Append("&#").Append(((int)ch).ToString(CultureInfo.InvariantCulture)).Append(';');
            start = i + 1;
        }
        return result is null ? text : result.Append(text, start, text.Length - start).ToString();
    }
}
