using System;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using Immutive.Optimize;
using Vendor;
using static Immutive.Optimize.OptimizationKind;

// The client supplies only a PackageReference. No attributes, explicit binding or method list.
internal static class Codes
{
    public static string Prefix(string s) => s.Split('|')[0];
    public static string Pair(string s) => s.Split(new[] { '\0', '界' }, 2).First();
    public static string Optional(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        return s.Split(":", 2).FirstOrDefault();
    }
    public static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    public static decimal Amount(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);
    // 2 is also the literal emitted for TrimEntries. Verify the overload, not just the value.
    public static string Trim(string s) => s.Split(new[] { '|' }, StringSplitOptions.TrimEntries)[0];
    public static string Whole(string s) => s.Split('|', 1)[0];
    public static string Double(string s) => s.Split("::")[0];
    public static string Other(string s) => s.Split('|')[1];
    public static NumberStyles Style;
    public static int Mutable(string s) => int.Parse(s, Style, CultureInfo.InvariantCulture);
}

internal sealed class Provider : IFormatProvider
{
    internal int Calls;
    public object GetFormat(Type type) { Calls++; return CultureInfo.InvariantCulture.GetFormat(type); }
}

internal static class Program
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static void Throws<T>(Action call) where T : Exception
    {
        try { call(); }
        catch (T) { return; }
        throw new InvalidOperationException("expected " + typeof(T).Name);
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private delegate bool TryDate(string text, string format, IFormatProvider provider, DateTimeStyles style, out DateTime result);
    private static readonly TryDate RawDate = DateTime.TryParseExact;
    private static readonly Func<BigInteger,int,BigInteger> RawPow = BigInteger.Pow;
    private static readonly Func<string,IFormatProvider,BigInteger> RawBig = BigInteger.Parse;

    // Always exercise the same site, including after warmup. The delegates above are unmodified BCL oracles.
    private static bool ParseDate(string text, string format, IFormatProvider provider, DateTimeStyles style, out DateTime value) =>
        DateTime.TryParseExact(text,format,provider,style,out value);
    private static void Date(string text, string format, IFormatProvider provider, DateTimeStyles style = DateTimeStyles.None)
    {
        bool actual = ParseDate(text,format,provider,style,out var a);
        bool expected = RawDate(text,format,provider,style,out var b);
        Check(actual == expected && a.ToBinary() == b.ToBinary(), $"date {text}/{format}");
    }
    private static BigInteger GetPower(BigInteger n, int exponent) => BigInteger.Pow(n,exponent);
    private static BigInteger ParseBig(string text) => BigInteger.Parse(text,Inv);
    private static void Power(BigInteger n, int exponent) =>
        Check(GetPower(n,exponent) == RawPow(n,exponent), "power");
    private static void Big(string text) => Check(ParseBig(text) == RawBig(text,Inv), "big");
    private static decimal Number(string text, IFormatProvider provider) => decimal.Parse(text,provider);
    private static string Prefix(string text) => Codes.Prefix(text);

    private static void Main(string[] args)
    {
        bool replaced = args[0] == "replaced", off = args[0] is "off" or "unwoven";
        Expression<Func<string,string>> tree = s => Codes.Prefix(s);
        Check(((MethodCallExpression)tree.Body).Method == ((Func<string,string>)Codes.Prefix).Method, "expression");
        foreach (Delegate method in new Delegate[] { (Func<string,string>)Codes.Trim, (Func<string,string>)Codes.Whole,
                     (Func<string,string>)Codes.Double, (Func<string,string>)Codes.Other, (Func<string,int>)Codes.Mutable })
            Check(Optimizer.Inspect(method.Method) == Unsupported, method.Method.Name);

        const int count = 1100;
        for (int i = 0; i < count; ++i)
        {
            Date("2000/02/29", "yyyy'/'M'/'d", Inv);
            Date("2024-12-31", "yyyy-MM-dd", Inv);
            Power(10,i%29);
            Big("123456789");
            Check(Number("123.450", Inv) == 123.450m && Codes.Amount("1.20") == 1.2m && Codes.Hex("10") == 16, "numbers");
            Check(Prefix("abc|other") == "abc" && Codes.Pair("a界b\0c") == "a" && Codes.Optional("ab:c") == "ab", "prefix");
            Check(Codes.Trim(" a |b") == "a" && Codes.Whole("a|b") == "a|b" &&
                  Codes.Double("a:b::c") == "a:b" && Codes.Other("a|b") == "b", "near miss");
            Codes.Style = i%2 == 0 ? NumberStyles.Integer : NumberStyles.HexNumber;
            Check(Codes.Mutable("10") == (i%2 == 0 ? 10 : 16), "mutable style");
            Check(Reader.Line("a\nb") == (replaced ? "replaced/a\nb" : "a"), "loaded DLL");
            Check(Reader.Counter("10") == 11+i, "replayed effect");
        }
        Check(State.Effects == count && State.LineCalls == (replaced ? count : 0), "dropped effects");
        Check(Optimizer.GetStatus((Func<string,string>)Codes.Prefix) == (off ? Inactive : FirstSegment), "source split");
        Check(Optimizer.GetStatus((Func<string,int>)Codes.Hex) == (off ? Inactive : InvariantNumber), "style");
        Check(Optimizer.GetStatus((Func<string,decimal>)Codes.Amount) == (off ? Inactive : InvariantNumber), "source parse");
        Check(Optimizer.GetStatus((Func<string,string>)Reader.Line) == (off || replaced ? Inactive : FirstSegment), "reference");
        string unchanged = new string('a',8);
        Check(ReferenceEquals(Prefix(unchanged),unchanged) && !ReferenceEquals(Prefix("ab|c"),Prefix("ab|c")), "identity");

        foreach (string s in new[] { "0001/01/01", "9999/12/31", "0000/01/01", "1900/02/29", "2000/02/29",
                     "2020/02/30", "2001/00/01", "2022/2/5", "2022/02/00", "202A/02/28", "2021/2/5\0",
                     "12/25", "1/1", "22/31", "123/1", "１２３/1", null, "" })
            foreach (string format in new[] { "yyyy'/'M'/'d", "yyyy/MM/dd", "M'/'d", "yyyy-M-d", null })
                Date(s,format,Inv);
        Date(" 2000/02/29","yyyy/MM/dd",Inv,DateTimeStyles.AllowLeadingWhite);
        var culture = (CultureInfo)Inv.Clone();
        culture.DateTimeFormat.DateSeparator = ".";
        Date("2000.02.29","yyyy/MM/dd",culture);
        Date("2000/02/29","yyyy/MM/dd",culture);
        foreach (int n in new[] { 10, -10, 0, 2 })
            foreach (int power in new[] { 0, 1, 28, 29, 100 }) Power(n,power);
        foreach (string s in new[] { "0", "01", " 11 ", "+11", "-123", "999999999", "1000000000", new string('9',129) })
            Big(s);
        var provider = new Provider();
        for (int i=0; i<2; ++i)
        {
            Check(Number("1.5",provider) == 1.5m, "custom provider");
            Throws<NullReferenceException>(() => Prefix(null));
            Throws<ArgumentException>(() => ParseDate("2000/02/29","yyyy/MM/dd",Inv,(DateTimeStyles)int.MaxValue,out _));
            Throws<ArgumentOutOfRangeException>(() => GetPower(10,-1));
            Throws<ArgumentNullException>(() => ParseBig(null));
            Throws<FormatException>(() => ParseBig("1234x"));
            Throws<FormatException>(() => Number("oops",Inv));
            Throws<OverflowException>(() => Number(new string('9',64),Inv));
        }
        Check(provider.Calls == 2, "provider call count");
        CultureInfo.CurrentCulture = culture;
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        Check(Number("1,5",null) == 1.5m && Number("1,5",Inv) == 15m, "ambient culture");
        CultureInfo.CurrentCulture = Inv;
        Check(Number("1,5",null) == 15m, "changed culture");
        Console.WriteLine($"PASS package {args[0]} effects={State.Effects}");
    }
}
