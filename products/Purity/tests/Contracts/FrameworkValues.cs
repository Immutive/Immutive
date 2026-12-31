using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class FrameworkValues
{
    public static async Task Run(PortableExecutableReference[] framework, ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string effect = "PURE001", risk = "PURE002", unknown = "PURE003";
        int passed = 0;
        var baseline = CSharpCompilation.Create("Values", references: framework,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        foreach (string clock in new[] { "GetUtcNow()", "GetLocalNow()", "GetTimestamp()" })
        {
            string read = "TimeProvider.System." + clock;
            string result = clock == "GetTimestamp()" ? "long" : "DateTimeOffset";
            await Check($"{result} F() => {read};", effect, read);
            await Check($"{result} F(object o) => {read};", effect, read);
            await Check($"{result} F(TimeProvider p) => p.{clock};", unknown);
        }
        await Check("long F() { var c = TimeProvider.System; return c.GetUtcNow().Ticks; }", effect);
        await Check("long F() => Clock.GetTimestamp();", extra:
            "static class Clock { public static long GetTimestamp() => 17; }");
        await Check("long F() => TimeProvider.System.GetTimestamp();", unknown, extra:
            "class TimeProvider { public static TimeProvider System => new(); public long GetTimestamp() => 1; }");
        await Check("long F() => false ? TimeProvider.System.GetTimestamp() : 42;");
        foreach (string expr in new[] { "System.IO.Path.GetRandomFileName()", "System.IO.Path.GetTempPath()",
            "System.IO.File.GetLastWriteTimeUtc(s)", "System.IO.File.GetAttributes(s)",
            "System.IO.Directory.GetCreationTime(s)", "System.IO.Directory.EnumerateFiles(s)",
            "Environment.ProcessorCount", "Environment.CommandLine", "Environment.WorkingSet",
            "Environment.ExpandEnvironmentVariables(s)", "TimeZoneInfo.GetSystemTimeZones()" })
            await Check($"int F(string s) {{ _ = {expr}; return 1; }}", effect, expr);
        await Check("string F() => TimeProvider.System.LocalTimeZone.Id;", effect);
        await Check("string F(TimeProvider p) => p.LocalTimeZone.Id;", unknown);
        await Check("long F(TimeProvider p) { var c = TimeProvider.System; c = p; return c.GetTimestamp(); }", unknown);
        await Check("int F(uint x) => System.Numerics.BitOperations.PopCount(x);");
        await Check("uint F(uint x) => System.Numerics.BitOperations.RotateRight(x, 3);");
        await Check("int F(uint x) => System.Numerics.BitOperations.Log2(x);");
        await Check("int F(ulong x) => System.Numerics.BitOperations.LeadingZeroCount(x);");
        await Check("int F(int x) => int.PopCount(x) + int.TrailingZeroCount(x);");
        await Check("bool F(int x) => int.IsOddInteger(x) && int.IsPositive(x);");
        await Check("bool F(uint x) => uint.IsPow2(x);");
        await Check("uint F(uint x) => uint.RotateLeft(x, Environment.ProcessorCount);", effect);
        await Check("string F() => \"i\".ToUpper(null);", effect);
        await Check("string F() => \"I\".ToLower(null);", effect);
        await Check("char F() => char.ToUpper('i', null);", risk);
        await Check("char F() => char.ToLower('I', null);", risk);
        await Check("string F() => \"x\".Remove(-1);", risk);
        await Check("string F(string s, int start) => s.Remove(start);", risk);
        await Check("string F() => \"x\".Remove(Environment.TickCount);", effect);
        await Check("int F(int x) => Math.Sign(x);");
        await Check("int F(float x) => Math.Sign(x);", risk);
        await Check("float F(float x) => Math.Abs(x);");
        await Check("double F(double x, double y) => double.Hypot(x,y);");
        await Check("double F(double x) => double.SinPi(x) + double.Log2P1(x);");
        await Check("double F(double x) => double.Round(x, 2);");
        await Check("int F(int x) => int.Abs(x);", risk);
        await Check("int F(int x) => x == int.MinValue ? 0 : int.Abs(x);");
        await Check("int F(int x) => int.Clamp(x, 0, 100);");
        await Check("int F(int x) => int.Clamp(x, 2, 1);", risk);
        await Check("decimal F(decimal x) => decimal.Add(x, 1m);", risk);
        await Check("long F(double x) => BitConverter.DoubleToInt64Bits(x);");
        await Check("int F(float x) => BitConverter.SingleToInt32Bits(x);");
        await Check("long F(uint x) => Convert.ToInt64(x);");
        await Check("int F(uint x) => Convert.ToInt32(x);", risk);
        await Check("uint F(int x) => Convert.ToUInt32(x);", risk);
        await Check("int F(double x) => Convert.ToInt32(x);", risk);
        await Check("double F(decimal x) => Convert.ToDouble(x);");
        await Check("decimal F(float x) => Convert.ToDecimal(x);", risk);
        await Check("int F(object x) => Convert.ToInt32(x);", unknown);
        await Check("long F() => Convert.ToInt64(Environment.TickCount);", effect, "Environment.TickCount");
        await Check("long F(object x) => GC.GetTotalAllocatedBytes(false);", effect);
        await Check("long F() => GC.GetAllocatedBytesForCurrentThread();", effect);
        foreach (string os in new[] { "Android", "Browser", "FreeBSD", "IOS", "Linux", "MacCatalyst",
            "MacOS", "TvOS", "Wasi", "WatchOS", "Windows" })
            await Check($"bool F() => OperatingSystem.Is{os}();", effect, $"OperatingSystem.Is{os}()",
                reason: "target platform");
        await Check("bool F() => OperatingSystem.IsWindows();", extra:
            "static class OperatingSystem { public static bool IsWindows() => true; }");
        await Check("bool F() => OperatingSystem.IsWindows();", effect, "Environment.TickCount", extra:
            "static class OperatingSystem { public static bool IsWindows() => Environment.TickCount > 0; }");
        await Check("bool F() => false && OperatingSystem.IsLinux();");
        foreach (string type in new[] { "byte", "ushort", "uint", "ulong" })
            await Check($"int F({type} x) => {type}.Sign(x);");
        await Check("int F() => uint.Sign((uint)Environment.TickCount);", effect, "Environment.TickCount");
        await Check("bool F(char c) => System.Text.Ascii.IsValid(c);");
        await Check("bool F(byte b) => System.Text.Ascii.IsValid(b);");
        await Check("bool F() => System.Text.Ascii.IsValid(default(ReadOnlySpan<byte>));", unknown);
        await Check("bool F() => System.Text.Ascii.IsValid((byte)Environment.TickCount);", effect, "Environment.TickCount");
        foreach (string type in new[] { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong" })
            await Check($"{type} F({type} x) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x);");
        await Check("int F() => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(Environment.TickCount);",
            effect, "Environment.TickCount");
        await Check("void F() => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(default(ReadOnlySpan<int>), default(Span<int>));",
            unknown);
        await Check("int F(int x) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x);",
            effect, "Environment.TickCount", extra: "namespace System.Buffers.Binary { static class BinaryPrimitives { " +
            "public static int ReverseEndianness(int x) => Environment.TickCount; } }");
        await Check("bool F(char c) => char.IsBetween(c, 'a', 'z');");
        await Check("bool F(string s) => char.IsDigit(s, 0);", risk);
        await Check("string F() => 1234.ToString();");
        await Check("string F() => (-1).ToString();", effect);
        await Check("string F(int x) => x.ToString();", unknown);
        await Check("string F(uint x) => x.ToString();");
        await Check("string F(double x) => x.ToString((IFormatProvider)null);", effect);
        await Check("string F(string s) => (s ?? \"\").ToUpper(CultureInfo.InvariantCulture);");
        await Check("string F(string s) => (s ?? \"\").ToLower(CultureInfo.CurrentCulture);", effect);
        await Check("char F(char c) => char.ToUpper(c, CultureInfo.InvariantCulture);");
        await Check("bool F() => \"a\".StartsWith(\"A\", true, CultureInfo.InvariantCulture);");
        await Check("bool F() => \"a\".StartsWith(\"A\", true, null);", effect);
        await Check("bool F() => string.Equals(\"i\", \"I\", StringComparison.InvariantCultureIgnoreCase);");
        await Check("bool F(string s, StringComparison mode) => mode == StringComparison.InvariantCulture && string.Equals(s, \"X\", mode);");
        await Check("bool F(string s) => string.Equals(s,\"x\", (StringComparison)1234);", unknown);
        await Check("bool F(string s) => string.Equals(s, \"X\", StringComparison.Ordinal) && string.Equals(s,\"x\", StringComparison.CurrentCulture);", effect);
        await Check("int F(int x) => Convert.ToInt32(x);", effect, "Environment.TickCount", extra:
            "class Convert { public static int ToInt32(int x) => Environment.TickCount; }");
        await Check("int F(double x) => Math.Sign(x);", risk);
        await Check("int F(float x) => MathF.Sign(x);", risk);
        await Check("int F(int x) => Math.Sign(x + Environment.TickCount);", effect);
        foreach (var name in new[] { "Acosh", "Asinh", "Atanh", "Cosh", "Sinh", "Tanh", "BitIncrement", "BitDecrement" })
            await Check($"double F(double x) => Math.{name}(x);");
        await Check("double F(double x) => Math.CopySign(x, -1d);");
        await Check("double F(double x) => Math.FusedMultiplyAdd(x,x,x);");
        await Check("int F(double x) => Math.ILogB(x);");
        await Check("double F(double x) => Math.ScaleB(x,3);");
        await Check("bool F(char c) => char.IsAsciiDigit(c) || char.IsPunctuation(c);");
        await Check("bool F(char c) => char.IsUpper(c) && c.Equals('X');");
        await Check("bool F(double x) => double.IsNormal(x) || double.IsSubnormal(x);");
        await Check("int F(decimal x) => x.CompareTo(0m);");
        await Check("bool F(int x) => x.Equals(0);");
        await Check("string F(string s) => (s ?? \"\").Trim('-').Replace(\"a\", \"b\");");
        await Check("string F(string s) => (s ?? \"\").Replace(\"\", \"a\");", risk);
        await Check("string F(string s) => (s ?? \"\").PadLeft(6,'0');");
        await Check("string F(string s,int n) => (s ?? \"\").PadRight(n);", risk);
        await Check("bool F(string s) => (s ?? \"\").Contains('a');");
        await Check("string F(string s) => (s ?? \"\").Replace(\"a\", \"b\", StringComparison.OrdinalIgnoreCase);");
        await Check("string F(string s) => (s ?? \"\").Replace(\"a\", \"b\", StringComparison.CurrentCulture);", effect);
        await Check("bool F(string s) => (s ?? \"\").StartsWith(\"a\");", effect);
        await Check("int F(string s) => (s ?? \"\").IndexOf('a', 2);", risk);
        await Check("string F(string s) => (s ?? \"\").PadLeft(Environment.TickCount);", effect);
        foreach (string type in new[] { "sbyte", "byte", "short", "ushort", "uint", "ulong", "decimal", "float", "double" })
        {
            await Check($"{type} F({type} v) => Math.Min(v, {type}.MaxValue);");
            await Check($"{type} F({type} v) => Math.Clamp(v, ({type})0, ({type})10);");
            await Check($"{type} F({type} v) => Math.Clamp(v, ({type})2, ({type})1);", risk);
        }
        await Check("short F(short v) => Math.Abs(v);", risk);
        await Check("double F(double x) => Math.Sqrt(x) / 0d;");
        await Check("float F(float x) => MathF.Abs(x) + MathF.Round(x, 2);");
        await Check("decimal F(decimal x) => Math.Round(x, 3, MidpointRounding.ToEven);");
        await Check("float F(float x) => MathF.Round(x, 7);", risk);
        await Check("double F(double x, int n) => Math.Round(x, n);", risk);
        await Check("double F(double x) => Math.Round(x, (MidpointRounding)99);", risk);
        await Check("bool F(double x, float y) => double.IsFinite(x) && !float.IsNaN(y);");
        foreach (var type in new[] { "float", "double" })
        {
            await Check($"bool F({type} x, {type} y) => x.Equals(y);");
            await Check($"bool F({type} x) => {type}.NaN.Equals(x);");
            await Check($"int F({type} x) => {type}.IsNaN(x) ? {type}.NaN.GetHashCode() : x.GetHashCode();");
            await Check($"bool F({type} x) => x.Equals(({type})Environment.TickCount);", effect, "Environment.TickCount");
            await Check($"int F() => (({type})Environment.TickCount).GetHashCode();", effect, "Environment.TickCount");
            await Check($"bool F({type} x, {type} y) => x.Equals((object)y);", unknown);
            await Check($"bool F({type} x, {type} y) => ((IEquatable<{type}>)x).Equals(y);", unknown);
            await Check($"int F({type}? x) => x.GetHashCode();", unknown);
        }
        await Check("int F(string x) => x.GetHashCode();", effect, "x.GetHashCode()", reason: "process-dependent hash");
        await Check("int F(string x) => x.GetHashCode(StringComparison.Ordinal);", effect, reason: "process-dependent hash");
        await Check("int F() => string.GetHashCode(default(ReadOnlySpan<char>));", effect, reason: "process-dependent hash");
        await Check("int F() => string.GetHashCode(default(ReadOnlySpan<char>), StringComparison.OrdinalIgnoreCase);",
            effect, reason: "process-dependent hash");
        await Check("int F() => false ? \"x\".GetHashCode() : 42;");
        await Check("int F(int x) => x.GetHashCode();");
        await Check("int F() => System.Threading.Thread.GetCurrentProcessorId();", effect, reason: "runtime state");
        await Check("bool F() => System.Threading.Thread.CurrentPrincipal == null;", effect);
        await Check("int F() => AppDomain.CurrentDomain.Id;", effect);
        await Check("TimeSpan F() => GC.GetTotalPauseDuration();", effect, reason: "runtime state");
        await Check("void F() { _ = GC.GetConfigurationVariables(); }", effect);
        await Check("void F() { GC.WaitForPendingFinalizers(); }", effect, reason: "runtime state");
        await Check("void F() { System.Threading.Thread.Sleep(1); }", effect, reason: "runtime state");
        await Check("int F() => System.Threading.Interlocked.Increment(ref Store.Total);", effect,
            extra: "static class Store { public static int Total; }", reason: "may change an argument");
        await Check("void F() { GC.Collect(); }", effect, reason: "may change external state");
        await Check("void F() { GC.AddMemoryPressure(1); }", effect, reason: "may change external state");
        await Check("void F() { System.IO.File.Delete(\"x\"); }", effect, reason: "may change external state");
        await Check("bool F(string s) => System.IO.File.Exists(s);", effect, reason: "file system");
        await Check("DateTimeOffset F() => TimeProvider.System.GetUtcNow();", effect, reason: "system clock");
        await Check("Guid F() => Guid.NewGuid();", effect, reason: "randomness");
        await Check("string F(string s) => s.ToUpper();", effect, reason: "current culture");
        await Check("void F() { GC.Collect(); }", extra: "static class GC { public static void Collect() {} }");
        await Check("int F(User x) => x.GetHashCode();", unknown, extra:
            "readonly struct User { public override int GetHashCode() => Environment.TickCount; }");
        await Check("string F(char c) => new string(c, 0);");
        await Check("string F() => new string(' ', 3);");
        await Check("string F() => new(count: 2, c: 'a');");
        await Check("string F() => new string(' ', -1);", risk, "new string(' ', -1)");
        await Check("string F() => new string(' ', int.MaxValue);", risk);
        await Check("string F(int levels) => new string(' ', levels * 2);", risk, "new string(' ', levels * 2)");
        await Check("string F(int n) => new string(count: n, c: ' ');", risk);
        await Check("string F() => new string((char)Environment.TickCount, 1);", effect, "Environment.TickCount");
        await Check("string F() => new string(' ', Environment.TickCount);", effect, "Environment.TickCount");
        await Check("string F() => new string(new char[] { 'x' });", unknown);
        await Check("float F(float x) => checked(x * x);");
        await Check("double F(decimal x) => (double)x;");
        await Check("decimal F(double x) => (decimal)x;", risk);
        await Check("byte F(int x) => checked((byte)x);", risk);
        await Check("int F(char x) => checked((int)x);");
        await Check("uint F(uint x) => x / 3u;");
        await Check("ulong F(ulong x, ulong n) => x / n;", risk);
        await Check("float F(float x) => MathF.Abs(Environment.TickCount + x);", effect, "Environment.TickCount");
        await Check("float F(float x) => System.MathF.Abs(x);", effect, "Environment.TickCount",
            "namespace System { static class MathF { public static float Abs(float x) => Environment.TickCount; } }");

        await Check("DateOnly F() => new(2024, 2, 29);");
        await Check("DateOnly F() => new(2023, 2, 29);", risk);
        await Check("TimeOnly F() => new(23, 59, 59, 999);");
        await Check("TimeOnly F() => new(24, 0);", risk);
        await Check("TimeOnly F(TimeOnly t, TimeSpan duration) => t.Add(duration);");
        await Check("int F() => DateTime.DaysInMonth(month: 2, year: 2000);");
        await Check("int F(int n) => DateTime.DaysInMonth(2000, n);", risk);
        await Check("bool F() => DateTime.IsLeapYear(0);", risk);
        await Check("int F(Guid id) => id.ToString().Length;");
        await Check("TimeSpan F(long ticks) => TimeSpan.FromTicks(ticks);");
        await Check("TimeSpan F(DateTimeOffset end, DateTimeOffset start) => end - start;");
        await Check("int F(DateOnly start, DateOnly end) => end.DayNumber - start.DayNumber;");
        await Check("bool F(DateOnly a, DateOnly b) => a <= b && a != DateOnly.MinValue;");
        await Check("long F(TimeOnly a, TimeOnly b) => (a - b).Ticks;");
        await Check("DateTime F(DateOnly date, TimeOnly time) => date.ToDateTime(time);");
        await Check("DateOnly F(DateTimeOffset d) => DateOnly.FromDateTime(d.UtcDateTime);");
        await Check("long F(DateTimeOffset d) => d.ToUnixTimeSeconds();");
        await Check("double F(TimeSpan d) => d.TotalHours + d.Minutes;");
        await Check("DateOnly F(DateOnly d, int n) => d.AddDays(n);", risk);
        await Check("TimeSpan F(TimeSpan t, TimeSpan u) => t + u;", risk);
        await Check("TimeSpan F(TimeSpan t) => -t;", risk);
        await Check("DateTime F(DateTimeOffset d) => d.LocalDateTime;", unknown);
        await Check("DateTimeOffset F(DateTime d) => new(d);", unknown);
        await Check("DateTimeOffset F(DateTime d) => d;", unknown);
        await Check("DateTime F(DateTime d) => d.ToUniversalTime();", unknown);
        await Check("DateOnly F() => DateOnly.FromDateTime(DateTime.Today);", effect, "DateTime.Today");
        await Check("DateOnly F(string value) => DateOnly.Parse(value);", unknown);
        await Check("bool F(Guid x) => x != Guid.Empty && !x.Equals(default(Guid));");
        await Check("string F(Guid x) => x.ToString(\"D\");");
        await Check("Guid F(string s) => Guid.Parse(s);", risk);
        await Check("Guid F() => Guid.NewGuid();", effect, "Guid.NewGuid()");
        await Check("Guid F() => Guid.CreateVersion7();", effect);
        await Check("int F() => System.DateOnly.MinValue.Year;", effect, "Environment.TickCount",
            "namespace System { readonly struct DateOnly { public static DateOnly MinValue => default; public int Year => Environment.TickCount; } }");

        await Check("string F(string s) => (s ?? string.Empty).Trim().ToLowerInvariant();");
        await Check("bool F(string s) => s != null && s.StartsWith(\"PO\", StringComparison.Ordinal);");
        await Check("bool F(string s, string t) => s != null && t != null && s.EndsWith(t, StringComparison.OrdinalIgnoreCase);");
        await Check("bool F(string s, string t) => s != null && s.Contains(t);", risk);
        await Check("bool F(string s) => s.StartsWith(\"X\", StringComparison.Ordinal);", risk);
        await Check("bool F(string s) => s != null && s.StartsWith(\"X\");", effect);
        await Check("bool F(string s) => s != null && s.Contains(\"X\", StringComparison.CurrentCulture);", effect);
        await Check("int F(string s) => s is null ? 0 : s.IndexOf(':');");
        await Check("int F(string s) => s is null ? 0 : s.IndexOf(\"aa\");", effect);
        await Check("char F(char c) => char.ToUpperInvariant(c);");
        await Check("char F(char c) => char.ToUpper(c);", effect);
        await Check("string F(string s) => s.ToLower();", effect);
        await Check("bool F(string s) => s.EndsWith(\"x\");", effect);
        await Check("int F(string s) => s.LastIndexOf(\"x\");", effect);
        await Check("int F(string s) => string.Compare(s, \"x\");", effect);
        await Check("int F(string s) => s.CompareTo(\"x\");", effect);
        await Check("bool F(string s) => s.StartsWith(\"x\", StringComparison.CurrentCultureIgnoreCase);", effect);
        await Check("bool F(string s, StringComparison mode) => s.StartsWith(\"x\", mode);", unknown);
        await Check("bool F(string s) => (s ?? \"\").StartsWith('x');");
        await Check("bool F(string s) => (s ?? \"\").Contains(\"x\");");
        await Check("bool F(string s) => (s ?? \"\").StartsWith(\"x\", StringComparison.InvariantCulture);");
        await Check("int F(string s) => s.IndexOf(\"x\", 0, StringComparison.Ordinal);", risk);
        await Check("int F(string s) => s.IndexOf(\"x\", 0, StringComparison.CurrentCulture);", effect);
        await Check("bool F(char c) => char.IsDigit(c);");
        await Check("string F(int n) => n.ToString(CultureInfo.InvariantCulture);");
        await Check("string F(decimal n) => n.ToString(\"0.##\", CultureInfo.InvariantCulture);");
        await Check("string F(decimal n) => n.ToString(provider: CultureInfo.InvariantCulture, format: \"000.00\");");
        await Check("string F(double n) => n.ToString(\"0.000\", CultureInfo.InvariantCulture);");
        await Check("string F(int n) => n.ToString(\"#0\", CultureInfo.InvariantCulture);");
        await Check("string F(decimal n, string format) => n.ToString(format, CultureInfo.InvariantCulture);", risk);
        await Check("string F(int n) => n.ToString(\"Q\", CultureInfo.InvariantCulture);", risk);
        await Check("string F(int n) => n.ToString(\"0.##\", CultureInfo.CurrentCulture);", effect, "CultureInfo.CurrentCulture");
        await Check("string F(decimal n) => n.ToString(\"0.##\");", effect);
        await Check("string F(int n) => n.ToString(Environment.TickCount == n ? \"0\" : \"1\", CultureInfo.InvariantCulture);",
            effect, "Environment.TickCount");
        await Check("string F(double n) => n.ToString();", effect);
        await Check("int F(string s) => int.Parse(s, CultureInfo.InvariantCulture);", risk);
        await Check("int F(string s) => int.Parse(s);", effect);

        await Check("int F(int? n) => n ?? 0;");
        await Check("int? F(int n) => n > 0 ? n : null;");
        await Check("int F(int? n) => n.GetValueOrDefault(3);");
        await Check("int F(int? n) => n.HasValue ? n.Value : 0;");
        await Check("int F(int? n, int? m) => n.HasValue ? m.Value : 0;", risk, "m.Value");
        await Check("int F(int? n) => (int)n;", risk);
        await Check("int? F(int? n) => n + 1;");
        await Check("int? F(int? n) => checked(n + 1);", risk);
        await Check("int? F(int? n, int? m) => n / m;", risk);
        await Check("decimal? F(decimal? n, decimal? m) => n + m;", risk);
        await Check("(string Key, int Count) F(string key, int n) => (key, n);");
        await Check("int F((DateOnly Day, int Count) pair) => pair.Day.Year + pair.Count;");
        await Check("ValueTuple<int,int,int,int,int,int,int,int> F() => new(1,2,3,4,5,6,7,8);", risk, "new(1,2,3,4,5,6,7,8)");
        await Check("ValueTuple<int,int,int,int,int,int,int,ValueTuple<int>> F() => new(1,2,3,4,5,6,7,new ValueTuple<int>(8));");
        await Check("ValueTuple<int,int,int,int,int,int,int,(int,int)> F() => new(1,2,3,4,5,6,7,(8,9));");
        await Check("ValueTuple<int,int,int,int,int,int,int,int> F() => default;");
        await Check("ValueTuple<int,int,int,int,int,int,int,int> F() => new(1,2,3,4,5,6,7,Environment.TickCount);",
            effect, "Environment.TickCount");
        await Check("KeyValuePair<Guid, int> F(Guid id, int n) => new(id, n);");
        await Check("int F(KeyValuePair<string, int> p) => p.Value;");
        await Check("int F(KeyValuePair<string, int[]> p) => p.Value[0];", unknown);
        await Check("int F((string Key, int[] Values) pair) => pair.Values[0];", unknown);
        await Check("int F((string Key, int Val) pair) => (pair.Val, Environment.TickCount).Item2;", effect, "Environment.TickCount");
        await Check("int? F(Input a) => a;", unknown,
            extra: "readonly struct Input { public static implicit operator int(Input x) => Environment.TickCount; }");
        await Check("(int, int) F((Input, int) a) => a;", unknown,
            extra: "readonly struct Input { public static implicit operator int(Input x) => Environment.TickCount; }");
        await Check("int F(int? n) => n.GetValueOrDefault(Environment.TickCount);", effect, "Environment.TickCount");

        await Check("bool F() => string.Compare(\"A\", \"B\", StringComparison.Ordinal) <= 0;");
        await Check("int F(string s, int n) => string.Compare(s, null, StringComparison.InvariantCulture);");
        await Check("int F(int? n) => n is null ? 0 : n.Value;");
        await Check("int F(int? n) => n != null ? n.Value : 0;");
        await Check("int F(int? n) => null == n ? 0 : n.Value;");
        await Check("int F(int? n) => n == null ? n.Value : 0;", risk, "n.Value");
        await Check("DateOnly F(DateOnly? n) => n != null ? n.Value : default;");
        await Check("DateOnly F(DateOnly? n) => null != n ? default : n.Value;", risk, "n.Value");
        await Check("int F(int? n, int? m) => n == m ? n.Value : 0;", risk);
        await Check("int F(int? n, int? m) => n != m ? n.Value : 0;", risk);
        await Check("int F(int? n) => n != 1 ? n.Value : 0;", risk);
        await Check("int F(int? n) => n.HasValue || n.Value > 0 ? 1 : 0;", risk);
        await Check("int F(int? n) => n.HasValue & n.Value > 0 ? 1 : 0;", risk);
        await Check("int F(int? n) { var x = n; if (x.HasValue) { x = null; return x.Value; } return 0; }", risk);
        await Check("decimal F(decimal x) => Math.Clamp(max: 0m, value: x, min: 2m);", risk);
        await Check("double F(double x) => Math.Round(x, mode: MidpointRounding.ToEven, digits: 15);");
        await Check("string F(string s) => (s ?? string.Empty).Replace('a', 'b');");
        await Check("Guid F(Guid x) => x == Guid.Empty ? default : x;");
        await Check("Guid F() => new Guid(\"not a guid\");", risk);
        await Check("DateTimeOffset F(DateTime day, TimeSpan zone) => new(day, zone);", unknown);
        await Check("DateOnly F() => new(month: 2, day: 29, year: 2000);");
        await Check("TimeOnly F() => new(12, 30, 0, 0, 1000);", risk);
        await Check("DateTime F(DateTime start, TimeSpan duration) => start + duration;", risk);
        await Check("TimeSpan F(DateTime end, DateTime start) => end - start;");
        await Check("DateOnly F() => new DateOnly(2020, 1, Environment.TickCount);", effect, "Environment.TickCount");
        await Check("int F(KeyValuePair<int, int> p) => new KeyValuePair<int, int>(p.Key, Environment.TickCount).Value;",
            effect, "Environment.TickCount");
        await Check("int F((int, int[]) p) => p.Item1;", unknown);
        await Check("int F((int, User) p) => p.Item2.X;", unknown, extra: "struct User { public int X; }");
        await Check("int F(Day p) => p.Year;", effect, "Environment.TickCount",
            "readonly struct Day { public int Year => Environment.TickCount; }");
        await Check("int F() => System.MathF.Abs(0);", unknown, extra:
            "namespace System { static class MathF { public static int Abs(int x) => HashCode.Combine(x); } }");

        Console.WriteLine($"PASS Purity framework value contracts ({passed} cases)");

        async Task Check(string code, string? expected = null, string? site = null, string extra = "", string? reason = null)
        {
            var tree = CSharpSyntaxTree.ParseText($$"""
                using System;
                using System.Globalization;
                using System.Collections.Generic;
                using Immutive.Purity;
                static class Rules { [Pure] static {{code}} }
                {{extra}}
                """, path: "Rule.cs");
            var input = baseline.AddSyntaxTrees(tree);
            CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
                input, out var output, out var generated);
            var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length > 0 || generated.Length > 0)
                throw new Exception($"{code}: {string.Join(", ", errors.Concat(generated))}");
            var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
            if (expected == null ? diagnostics.Length != 0 :
                diagnostics.Length != 1 || diagnostics[0].Id != expected ||
                diagnostics[0].Severity != (expected == risk ? DiagnosticSeverity.Info : DiagnosticSeverity.Warning) ||
                reason != null && !diagnostics[0].GetMessage().Contains(reason, StringComparison.Ordinal) ||
                site != null && tree.GetText().ToString(diagnostics[0].Location.SourceSpan) != site)
                throw new Exception($"{code}: expected {expected} {site}, got {string.Join(", ", diagnostics)}");
            passed++;
        }
    }
}
