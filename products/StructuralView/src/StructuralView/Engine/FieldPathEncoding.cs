using System;
using System.Text;

namespace Immutive.StructuralView.Engine;

// Linked into the generator so that saved IDs never depend on the compiler host's URI rules.
internal static class FieldPathEncoding
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    internal static string Encode(string member)
    {
        if (string.IsNullOrWhiteSpace(member)) throw new ArgumentException("Invalid field path segment.", nameof(member));
        var result = new StringBuilder();
        foreach (byte b in Utf8.GetBytes(member))
        {
            if (b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or
                >= (byte)'0' and <= (byte)'9' or (byte)'.' or (byte)'_' or (byte)'~' or (byte)'-')
                result.Append((char)b);
            else result.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return result.ToString();
    }
}
