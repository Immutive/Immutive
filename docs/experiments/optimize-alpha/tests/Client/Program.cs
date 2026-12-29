using System;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using Immutive.Optimize;
using Vendor;
using static Immutive.Optimize.OptimizationKind;

internal static class Program
{
    private static void Require(bool value, string test)
    {
        if (!value) throw new InvalidOperationException(test);
    }

    private static void Status<T>(Func<string,T> method, OptimizationKind expected)
    {
        var actual = Optimizer.GetStatus(method);
        Require(actual == expected, $"{method.Method.Name}: expected {expected}, got {actual}");
    }

    private static void Main(string[] args)
    {
        bool off = args[0] == "off", replaced = args[0] == "replaced";
        if (off) AppContext.SetSwitch("Immutive.Optimize.Disable", true);

        Expression<Func<string,string>> expression = s => Reader.Line(s);
        Require(expression.Body is MethodCallExpression call &&
            call.Method == ((Func<string,string>)Reader.Line).Method, "expression tree rewritten");
        Require(State.Initializations == 0, "type initialized before application call");
        Status<string>(Reader.Line, Inactive);
        Require(Optimizer.Inspect(((Func<string,string>)Reader.Line).Method) ==
            (off ? Disabled : replaced ? Unsupported : FirstSegment), "inspect");
        Status<string>(Reader.Line, Inactive);
        Require(State.Initializations == 0, "inspection triggered initializer");

        var one = Reader.Line("abc\r\ndef");
        var two = Reader.Line("abc\r\ndef");
        Require(State.Initializations == 1, "original initializer skipped");
        Require(one == (replaced ? "replaced/abc\r\ndef" : "abc") && two == one, "first line");
        Require(State.LineCalls == (replaced ? 2 : 0), "replacement line effects");
        Status<string>(Reader.Line, off ? Disabled : replaced ? Unsupported : FirstSegment);

        foreach (var method in typeof(NearMiss).GetMethods(System.Reflection.BindingFlags.Public |
                     System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            Require(Optimizer.Inspect(method) == (off ? Disabled : method.Name=="DifferentDelimiter" ? FirstSegment : Unsupported), method.Name);
        var indirect = Optimizer.Bind<int>(NearMiss.Indirect);
        Require(indirect("41") == 42 && indirect("41") == 42, "similar IL different target");
        var split = Optimizer.Bind<string>(NearMiss.DifferentDelimiter);
        Require(split("a;b") == "a" && split("a;b") == "a", "separator identity");
        var inv = CultureInfo.InvariantCulture;
        if (!replaced)
        {
            foreach (var value in new[] { null, "", new string('a',4), "x\ny", "\n", "ab\r", "A\0B\r\nC", "😀\n😀" })
            {
                var first = Reader.Line(value);
                var second = Reader.Line(value);
                var expected = string.IsNullOrEmpty(value) ? value : value.Split(new[] { '\r','\n' }).FirstOrDefault();
                Require(first == expected && second == expected, "split content");
                Require(ReferenceEquals(first, value) == ReferenceEquals(expected, value), "input identity");
                Require(ReferenceEquals(first, second) == (string.IsNullOrEmpty(expected) || ReferenceEquals(expected,value)),
                    "fresh nonempty prefix");
            }
        }

        Require(Reader.Amount("1.20") == (replaced ? 2.20m : 1.20m), "first decimal");
        Require(Reader.Amount("1.20") == (replaced ? 2.20m : 1.20m), "repeated decimal");
        Require(State.AmountCalls == (replaced ? 2 : 0), "replacement decimal effects");
        Status<decimal>(Reader.Amount, off ? Disabled : replaced ? Unsupported : InvariantNumber);

        foreach (var s in new[] { "1.200", "1.2", "-0", "0.00", "-0.00", "79228162514264337593543950334" })
        {
            decimal expected = decimal.Parse(s,inv);
            if (replaced) expected += 1m;
            for (int i = 0; i < 2; i++)
                Require(decimal.GetBits(Reader.Amount(s)).SequenceEqual(decimal.GetBits(expected)), "decimal bits");
        }
        foreach (var s in new[] { "-0", "0", "-0.0", "NaN", "Infinity", "5e-324", "1.23" })
            for (int i = 0; i < 2; i++)
                Require(BitConverter.DoubleToInt64Bits(Reader.Ratio(s)) ==
                    BitConverter.DoubleToInt64Bits(double.Parse(s,inv)), "double bits");
        Require(Reader.Number(" 42 ") == 42 && Reader.Large("-9223372036854775808") == long.MinValue, "integers");
        Status<int>(Reader.Number, off ? Disabled : InvariantNumber);
        Status<long>(Reader.Large, off ? Disabled : InvariantNumber);
        Status<double>(Reader.Ratio, off ? Disabled : InvariantNumber);

        for (int i = 0; i < 2; i++)
        {
            try { _ = Reader.Number(null); throw new InvalidOperationException("null accepted"); }
            catch (ArgumentNullException) { }
            try { _ = Reader.Number("2147483648"); throw new InvalidOperationException("overflow accepted"); }
            catch (OverflowException) { }
            try { _ = Reader.Amount("no"); throw new InvalidOperationException("invalid number accepted"); }
            catch (FormatException) { }
            try { _ = Blocked.Read("15"); throw new InvalidOperationException("initializer skipped"); }
            catch (TypeInitializationException e) when (e.InnerException is InvalidOperationException) { }
        }
        Require(State.FailedInitializations == 1 && Reader.Number(" 42 ") == 42, "failed type or stale result");
        Require(Reader.Counter("10") == 11 && Reader.Counter("10") == 12 && State.Effects == 2, "effects lost");
        Status<int>(Reader.Counter, off ? Disabled : Unsupported);
        Require(Reader.Unlisted("99") == 99, "unselected call");
        Status<int>(Reader.Unlisted, Inactive);

        State.Reenter = () => Recursive.Read("17");
        for (int i = 0; i < 2; i++)
        {
            try { _ = Recursive.Read("17"); throw new Exception("cached value hid failed initializer"); }
            catch (TypeInitializationException e) when (e.InnerException is InvalidOperationException) { }
        }
        Require(State.Nested == 17, "missing successful nested read");

        var bound = Optimizer.Bind<int>(Reader.Number);
        var other = Optimizer.Bind<int>(Reader.Counter);
        Require(bound("66") == 66 && other("66") == 69 && bound("66") == 66 && other("66") == 70,
            "manual binding or effects");
        Optimizer.ClearCurrentThread();
        Require(bound("66") == 66, "cache clear");
        var sameType = Optimizer.Bind<int>(Reader.Unlisted);
        Require(sameType("123") == 123 && sameType("123") == 123, "separate manual site");

        Exception failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                Require(Reader.Number("87") == 87 && Reader.Number("87") == 87, "worker result");
                Status<int>(Reader.Number, off ? Disabled : InvariantNumber);
            }
            catch (Exception error) { failure = error; }
        });
        worker.Start();
        worker.Join();
        if (failure != null) throw failure;
        Console.WriteLine($"PASS {args[0]} line={Optimizer.GetStatus((Func<string,string>)Reader.Line)} " +
            $"amount={Optimizer.GetStatus((Func<string,decimal>)Reader.Amount)} effects={State.Effects}");
    }
}
