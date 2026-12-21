using System;
using System.Text;

namespace Immutive.StructuralView.Engine;

// 生成と Reflection の両方で同じ名前を使う。置換後の ID は再解釈しない。
internal static class DisplayResourcePattern
{
    internal const string Default = "{Type}_{Member}";

    internal static string Key(string? pattern, string type, string member, string id, string ns)
    {
        if (string.IsNullOrWhiteSpace(pattern)) throw new ArgumentException("Expected a resource key pattern.");
        var key = new StringBuilder();
        for (int start = 0; start < pattern!.Length;)
        {
            int open = pattern.IndexOfAny(['{', '}'], start);
            if (open < 0)
            {
                key.Append(pattern, start, pattern.Length - start);
                break;
            }
            int close = pattern.IndexOf('}', open);
            if (close <= open) throw new ArgumentException("Unmatched brace in the resource key pattern.");
            key.Append(pattern, start, open - start).Append(pattern.Substring(open + 1, close - open - 1) switch
            {
                "Type" => type,
                "Member" => member,
                "Id" => id,
                "Namespace" => ns.Replace('.', '_'),
                var token => throw new ArgumentException($"Unknown resource key token '{token}'.")
            });
            start = close + 1;
        }
        var result = key.ToString();
        if (string.IsNullOrWhiteSpace(result)) throw new ArgumentException("Empty resource key.");
        return result;
    }
}
