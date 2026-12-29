using System.Globalization;

namespace Billing;

public static class Invoice
{
    public static decimal Total(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
}
