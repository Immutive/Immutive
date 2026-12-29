using Immutive.Purity;
using Vendor;

[assembly: AssumePure(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int))]
[assembly: AssumePureWhen(typeof(Codes), nameof(Codes.Match), typeof(string), typeof(string), typeof(CodeMode),
    WhenParameter = "mode", Is = CodeMode.Exact)]
[assembly: AssumePureWhen(typeof(Codes), nameof(Codes.Match), typeof(string), typeof(string), typeof(CodeMode),
    WhenParameter = "mode", Is = CodeMode.IgnoreCase)]

static class Rules
{
    [Pure]
    public static long Tax(int price, int rate) => Pricing.Tax(price, rate);

    [Pure]
    public static bool Matches(string a, string b, CodeMode mode) =>
        (mode == CodeMode.Exact || mode == CodeMode.IgnoreCase) && Codes.Match(a, b, mode);
}

static class Program
{
    public static void Main()
    {
        Console.WriteLine($"Tax: {Rules.Tax(100, 8)} cents");
        Console.WriteLine($"Ignore case: {Rules.Matches("ab", "AB", CodeMode.IgnoreCase)}");
        Console.WriteLine($"Rejected culture mode: {Rules.Matches("ab", "ab", CodeMode.CurrentCulture)}");

        try
        {
            Rules.Tax(100, -1);
            throw new InvalidOperationException("Expected a negative rate to be rejected");
        }
        catch (ArgumentOutOfRangeException error) when (error.StackTrace?.Contains("Vendor.Pricing.Tax(") == true)
        {
            Console.WriteLine($"{error.GetType().Name}: {error.ParamName}");
        }
    }
}
