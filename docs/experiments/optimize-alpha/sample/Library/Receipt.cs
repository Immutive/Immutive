using System.Globalization;
using System.Linq;

namespace ReceiptTools;

// No package or optimization attributes in the library.
public static class Receipt
{
    public static string Title(this string value) =>
        string.IsNullOrEmpty(value) ? value : value.Split(new[] { '\r', '\n' }).FirstOrDefault()!;

    public static decimal Amount(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    public static int Calls { get; private set; }
    public static int Next(string text) => ++Calls;
}
