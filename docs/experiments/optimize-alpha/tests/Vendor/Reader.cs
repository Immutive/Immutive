using System;
using System.Globalization;
using System.Linq;

namespace Vendor;

public static class State
{
    public static Func<int> Reenter;
    public static int Nested;
    public static int Initializations, LineCalls, AmountCalls, Effects, FailedInitializations;
}

public static class Reader
{
    static Reader() => State.Initializations++;

#if REPLACEMENT
    // Same assembly identity and method signatures, deliberately different behavior.
    public static string Line(string s)
    {
        State.LineCalls++;
        return "replaced/" + s;
    }

    public static decimal Amount(string s)
    {
        State.AmountCalls++;
        return decimal.Parse(s, CultureInfo.InvariantCulture) + 1m;
    }
#else
    public static string Line(string s) =>
        string.IsNullOrEmpty(s) ? s : s.Split(new[] { '\r', '\n' }).FirstOrDefault();

    public static decimal Amount(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);
#endif
    public static int Number(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    public static long Large(string s) => long.Parse(s, CultureInfo.InvariantCulture);
    public static double Ratio(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    public static int Unlisted(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    public static int Counter(string s)
    {
        State.Effects++;
        return int.Parse(s, CultureInfo.InvariantCulture) + State.Effects;
    }
}

public static class Blocked
{
    static Blocked()
    {
        State.FailedInitializations++;
        throw new InvalidOperationException("original initializer");
    }

    public static int Read(string s) => int.Parse(s, CultureInfo.InvariantCulture);
}

// A reentrant call can succeed even when the outer type initializer will fail.
public static class Recursive
{
    static Recursive()
    {
        State.Nested = State.Reenter();
        throw new InvalidOperationException("after inner success");
    }
    public static int Read(string value) => int.Parse(value, CultureInfo.InvariantCulture);
}

// Similar source and, in the first two cases, the same opcode pattern.
// The referenced runtime members must match, not just token positions.
public static class NearMiss
{
    public static int Ambient(string s) => int.Parse(s,CultureInfo.CurrentCulture);
    public static int Indirect(string s) => Parse(s,CultureInfo.InvariantCulture);
    private static int Parse(string s,IFormatProvider provider) => 1+int.Parse(s,provider);
    public static string DifferentDelimiter(string s) =>
        string.IsNullOrEmpty(s) ? s : s.Split(new[] { ';', '\n' }).FirstOrDefault();
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
    public static int Locked(string s) => int.Parse(s,CultureInfo.InvariantCulture);
    public static int WithHandler(string s)
    {
        try { return int.Parse(s,CultureInfo.InvariantCulture); }
        catch (FormatException) { return 0; }
    }
}
