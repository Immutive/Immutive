using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Immutive.Purity;

// Rules describe the resolved member, not an invocation. Never cache a receiver,
// argument proof, diagnostic, compilation or Roslyn symbol here.
internal enum FrameworkRule
{
    Unknown, Pure, MayThrow, Math, Text, Comparison, Numeric, Provider, IntegerText,
    Effect, Culture, Clock, Random, Interlocked
}

internal static class FrameworkCatalog
{
    private sealed class Family(string metadataName)
    {
        public readonly string Name = metadataName;
        public readonly Dictionary<string, FrameworkRule> Signatures = new(StringComparer.Ordinal);
        public readonly HashSet<string> StaticMutations = new(StringComparer.Ordinal);
        public readonly HashSet<string> StaticEffects = new(StringComparer.Ordinal);
    }

    private static readonly Dictionary<string, Family> Families = Build();

    internal static IEnumerable<string> Signatures()
    {
        foreach (var family in Families.Values)
        {
            foreach (var key in family.Signatures.Keys) yield return key;
            foreach (var key in family.StaticEffects) yield return family.Name + "." + key;
            foreach (var key in family.StaticMutations) yield return family.Name + "." + key;
        }
    }

    internal static string Category(FrameworkRule rule) => rule switch
    {
        FrameworkRule.Unknown => "Unknown",
        FrameworkRule.Pure or FrameworkRule.MayThrow => "Pure",
        FrameworkRule.Effect or FrameworkRule.Culture => "Impure",
        _ => "Conditional"
    };

    internal static FrameworkRule Lookup(Compilation compilation, ISymbol member)
    {
        if (member.ContainingType is not { Arity: 0, ContainingType: null } type ||
            !Families.TryGetValue(type.MetadataName, out var family) ||
            !Trusted(compilation, type, family.Name)) return FrameworkRule.Unknown;

        // For these external actions every static overload has the same effect.
        if (member is IMethodSymbol { IsStatic: true, MethodKind: MethodKind.Ordinary } &&
            (family.StaticEffects.Count != 0 || family.StaticMutations.Count != 0))
        {
            if (family.StaticEffects.Contains(member.Name)) return FrameworkRule.Effect;
            if (family.StaticMutations.Contains(member.Name)) return FrameworkRule.Interlocked;
        }
        if (member is not (IMethodSymbol { MethodKind: MethodKind.Ordinary, Arity: 0 } or IPropertySymbol))
            return FrameworkRule.Unknown;
        return member.GetDocumentationCommentId() is { } id && family.Signatures.TryGetValue(id, out var rule)
            ? rule : FrameworkRule.Unknown;
    }

    private static bool Trusted(Compilation compilation, INamedTypeSymbol type, string name)
    {
        var core = compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        if (SymbolEqualityComparer.Default.Equals(type, core.GetTypeByMetadataName(name))) return true;
        var assembly = type.ContainingAssembly;
        if (assembly == null || SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly)) return false;
        bool facade = name switch
        {
            "System.Diagnostics.Debug" => assembly.Name == "System.Diagnostics.Debug",
            "System.Threading.Thread" => assembly.Name == "System.Threading.Thread",
            "System.Console" => assembly.Name == "System.Console",
            "System.IO.File" or "System.IO.Directory" or "System.IO.Path" => assembly.Name == "System.IO.FileSystem",
            "System.Diagnostics.Stopwatch" => assembly.Name == "System.Diagnostics.DiagnosticSource",
            "System.Threading.Interlocked" => assembly.Name == "System.Threading",
            "System.Buffers.Binary.BinaryPrimitives" => assembly.Name == "System.Memory",
            _ => false
        };
        var token = assembly.Name == "System.Memory" ? MemoryToken : FrameworkToken;
        return facade && assembly.Identity.PublicKeyToken.AsSpan().SequenceEqual(token) &&
            SymbolEqualityComparer.Default.Equals(type, compilation.GetTypeByMetadataName(name));
    }

    private static readonly byte[] FrameworkToken = [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];

    private static readonly byte[] MemoryToken = [0xcc, 0x7b, 0x13, 0xff, 0xcd, 0x2d, 0xdd, 0x51];

    private static Dictionary<string, Family> Build()
    {
        var families = new Dictionary<string, Family>(StringComparer.Ordinal);
        Family Get(string type)
        {
            var key = type.Substring(type.LastIndexOf('.') + 1);
            if (!families.TryGetValue(key, out var family)) families.Add(key, family = new Family(type));
            if (family.Name != type) throw new InvalidOperationException(type);
            return family;
        }

        // Generate the same declaration IDs that Roslyn supplies for the target pack.
        // Parameters are fully qualified. Missing overloads fall through to normal inspection.
        void Methods(string type, FrameworkRule rule, string names, params string[] parameters)
        {
            string args = parameters.Length == 0 ? "" : "(" + string.Join(",", parameters) + ")";
            foreach (string name in names.Split(' '))
                Get(type).Signatures.Add("M:" + type + "." + name + args, rule);
        }

        void Reads(string type, string names, FrameworkRule rule = FrameworkRule.Effect)
        {
            foreach (string name in names.Split(' ')) Get(type).Signatures.Add("P:" + type + "." + name, rule);
        }

        void Effects(string type, string names)
        {
            foreach (string name in names.Split(' '))
                if (!Get(type).StaticEffects.Add(name)) throw new InvalidOperationException(type + "." + name);
        }

        const FrameworkRule pure = FrameworkRule.Pure, risk = FrameworkRule.MayThrow, math = FrameworkRule.Math,
            text = FrameworkRule.Text, culture = FrameworkRule.Culture, numeric = FrameworkRule.Numeric,
            comparison = FrameworkRule.Comparison, provider = FrameworkRule.Provider;
        const string i = "System.Int32", s = "System.String", c = "System.Char", b = "System.Boolean",
            mode = "System.StringComparison", info = "System.Globalization.CultureInfo", format = "System.IFormatProvider",
            rounding = "System.MidpointRounding", bits = "System.Numerics.BitOperations";
        string[] integers = ["System.SByte", "System.Byte", "System.Int16", "System.UInt16", i,
            "System.UInt32", "System.Int64", "System.UInt64"];
        string[] reals = ["System.Single", "System.Double", "System.Decimal"];
        foreach (string t in integers)
        {
            Methods(t, pure, "IsEvenInteger IsOddInteger IsPow2 LeadingZeroCount TrailingZeroCount PopCount", t);
            Methods(t, pure, "RotateLeft RotateRight", t, i);
            Methods("System.Buffers.Binary.BinaryPrimitives", pure, "ReverseEndianness", t);
            Methods(t, pure, "GetHashCode");
            Methods(t, risk, "DivRem", t, t);
            Methods("System.Math", risk, "DivRem", t, t);
            if (t is "System.SByte" or "System.Int16" or i or "System.Int64")
            {
                Methods(t, pure, "IsNegative IsPositive Sign", t);
                Methods(t, math, "Abs", t);
                Methods("System.Math", math, "Abs", t);
                Methods("System.Math", pure, "Sign", t);
                Methods(t, risk, "Log2", t);
                Methods(t, risk, "CopySign", t, t);
                Methods(t, pure, "MaxMagnitude MinMagnitude", t, t);
                Methods(t, FrameworkRule.IntegerText, "ToString");
            }
            else
            {
                Methods(t, pure, "Log2 Sign", t);
                Methods(t, pure, "ToString");
            }
        }
        foreach (string t in new[] { "System.UInt32", "System.UInt64" })
        {
            Methods(bits, pure, "IsPow2 LeadingZeroCount TrailingZeroCount PopCount Log2 RoundUpToPowerOf2", t);
            Methods(bits, pure, "RotateLeft RotateRight", t, i);
        }
        Methods(bits, pure, "IsPow2", i);
        Methods(bits, pure, "IsPow2", "System.Int64");
        Methods("System.Math", pure, "Abs", "System.Single");
        Methods("System.Math", math, "Sign", "System.Single");
        foreach (string t in new[] { i, "System.UInt32" })
        {
            Methods("System.Math", pure, "BigMul", t, t);
            Methods(t, pure, "BigMul", t, t);
        }
        const string bit = "System.BitConverter";
        Methods(bit, pure, "SingleToInt32Bits SingleToUInt32Bits", "System.Single");
        Methods(bit, pure, "DoubleToInt64Bits DoubleToUInt64Bits", "System.Double");
        Methods(bit, pure, "Int32BitsToSingle", i);
        Methods(bit, pure, "UInt32BitsToSingle", "System.UInt32");
        Methods(bit, pure, "Int64BitsToDouble", "System.Int64");
        Methods(bit, pure, "UInt64BitsToDouble", "System.UInt64");

        // Exact one-argument numeric conversions. No object/IConvertible dispatch,
        // no text parsing. Narrowing and floating-point to integer may overflow.
        const string convert = "System.Convert";
        var numbers = System.Linq.Enumerable.Concat(integers, reals);
        foreach (var source in numbers)
        {
            Methods(convert, pure, "ToBoolean ToSingle ToDouble", source);
            Methods(convert, source is "System.Single" or "System.Double" ? risk : pure, "ToDecimal", source);
            for (int index = 0; index < integers.Length; index++)
            {
                int input = Array.IndexOf(integers, source);
                // The ordered pairs are signed and unsigned at each width.
                bool contained = input >= 0 && (input == index || input / 2 < index / 2 &&
                    (index % 2 == 0 || input % 2 != 0));
                Methods(convert, contained ? pure : risk, "To" + integers[index].Substring(7), source);
            }
        }
        foreach (string t in numbers)
        {
            Methods(t, pure, "Equals CompareTo", t);
            foreach (string owner in new[] { t, "System.Math" })
            {
                Methods(owner, pure, "Min Max", t, t);
                Methods(owner, math, "Clamp", t, t, t);
            }
            Methods(t, culture, "Parse", s);
            Methods(t, numeric, "Parse", s, format);
            Methods(t, numeric, "ToString", format);
            Methods(t, numeric, "ToString", s, format);
        }
        foreach (string t in reals)
        {
            string library = t == "System.Single" ? "System.MathF" : "System.Math";
            Methods(t, culture, "ToString");
            Methods(t, culture, "ToString", s);
            if (t == "System.Single")
            {
                Methods(library, pure, "Min Max", t, t);
            }
            foreach (string owner in new[] { library, t })
            {
                Methods(owner, pure, "Abs Ceiling Floor Truncate Round", t);
                Methods(owner, math, "Round", t, i);
                Methods(owner, math, "Round", t, rounding);
                Methods(owner, math, "Round", t, i, rounding);
                if (t == "System.Decimal")
                {
                    Methods(owner, pure, "Sign", t);
                    continue;
                }
                Methods(owner, math, "Sign", t);
                Methods(owner, pure, "Acos Acosh Asin Asinh Atan Atanh BitDecrement BitIncrement Cbrt Cos Cosh " +
                    "Exp ILogB Log Log2 Log10 ReciprocalEstimate ReciprocalSqrtEstimate Sin Sinh Sqrt Tan Tanh", t);
                Methods(owner, pure, "Atan2 CopySign Log MaxMagnitude MinMagnitude Pow", t, t);
                Methods(owner, pure, "ScaleB", t, i);
                Methods(owner, pure, "FusedMultiplyAdd", t, t, t);
            }
            if (t == "System.Decimal") continue;
            Methods(t, pure, "GetHashCode");
            Methods(library, pure, "IEEERemainder", t, t);
            Methods(library, pure, "SinCos", t);
            Methods(t, pure, "SinCos SinCosPi", t);
            Methods(t, pure, "IsNaN IsInfinity IsFinite IsNegativeInfinity IsPositiveInfinity IsNegative IsPositive " +
                "IsNormal IsSubnormal IsInteger IsEvenInteger IsOddInteger IsRealNumber IsPow2 AcosPi AsinPi AtanPi " +
                "CosPi DegreesToRadians Exp10 Exp10M1 Exp2 Exp2M1 ExpM1 Log10P1 Log2P1 LogP1 RadiansToDegrees SinPi TanPi", t);
            Methods(t, pure, "Atan2Pi Hypot Ieee754Remainder MaxMagnitudeNumber MaxNumber MinMagnitudeNumber MinNumber", t, t);
            Methods(t, pure, "Lerp MultiplyAddEstimate", t, t, t);
            Methods(t, pure, "RootN", t, i);
        }
        Methods("System.Decimal", pure, "Compare Equals", "System.Decimal", "System.Decimal");
        Methods("System.Decimal", pure, "Negate", "System.Decimal");
        Methods("System.Decimal", risk, "Add Subtract Multiply Divide Remainder", "System.Decimal", "System.Decimal");
        Methods(b, pure, "Equals CompareTo", b);
        Methods(c, pure, "Equals CompareTo IsDigit IsLetter IsLetterOrDigit IsWhiteSpace IsLower IsUpper " +
            "ToLowerInvariant ToUpperInvariant IsControl IsHighSurrogate IsLowSurrogate IsSurrogate IsNumber " +
            "IsPunctuation IsSeparator IsSymbol IsAscii IsAsciiDigit IsAsciiLetter IsAsciiLetterLower IsAsciiLetterUpper " +
            "IsAsciiLetterOrDigit IsAsciiHexDigit IsAsciiHexDigitLower IsAsciiHexDigitUpper GetNumericValue GetUnicodeCategory", c);
        Methods("System.Text.Ascii", pure, "IsValid", c);
        Methods("System.Text.Ascii", pure, "IsValid", "System.Byte");
        Methods(c, pure, "IsBetween", c, c, c);
        Methods(c, pure, "IsSurrogatePair", c, c);
        Methods(c, risk, "IsDigit IsLetter IsLetterOrDigit IsWhiteSpace IsLower IsUpper IsControl IsHighSurrogate " +
            "IsLowSurrogate IsSurrogate IsNumber IsPunctuation IsSeparator IsSymbol GetNumericValue GetUnicodeCategory " +
            "IsSurrogatePair ConvertToUtf32", s, i);
        Methods(c, risk, "ConvertToUtf32", c, c);
        Methods(c, risk, "ConvertFromUtf32", i);
        Methods(c, culture, "ToLower ToUpper", c);
        Methods(c, provider, "ToLower ToUpper", c, info);

        // The runtime salts string hashes per process, even with ordinal comparison.
        Methods(s, FrameworkRule.Effect, "GetHashCode");
        Methods(s, FrameworkRule.Effect, "GetHashCode", mode);
        Methods(s, FrameworkRule.Effect, "GetHashCode", "System.ReadOnlySpan{System.Char}");
        Methods(s, FrameworkRule.Effect, "GetHashCode", "System.ReadOnlySpan{System.Char}", mode);
        Methods(s, pure, "IsNullOrEmpty IsNullOrWhiteSpace", s);
        Methods(s, pure, "CompareOrdinal Equals Concat", s, s);
        Methods(s, pure, "Concat", s, s, s);
        Methods(s, pure, "Concat", s, s, s, s);
        Methods(s, comparison, "Compare Equals", s, s, mode);
        Methods(s, risk, "CompareOrdinal", s, i, s, i, i);
        Methods(s, comparison, "Compare", s, i, s, i, i, mode);
        Methods(s, culture, "Compare", s, s);
        Methods(s, culture, "Compare", s, s, b);
        Methods(s, culture, "Compare", s, i, s, i, i);
        Methods(s, culture, "Compare", s, i, s, i, i, b);
        Methods(s, culture, "ToLower ToUpper");
        Methods(s, provider, "ToLower ToUpper", info);
        Methods(s, provider, "StartsWith EndsWith", s, b, info);
        Methods(s, culture, "StartsWith EndsWith CompareTo IndexOf LastIndexOf", s);
        Methods(s, culture, "IndexOf LastIndexOf", s, i);
        Methods(s, culture, "IndexOf LastIndexOf", s, i, i);
        const string trim = "Trim TrimStart TrimEnd";
        Methods(s, text, trim + " ToUpperInvariant ToLowerInvariant");
        Methods(s, text, trim + " StartsWith EndsWith IndexOf LastIndexOf Contains", c);
        Methods(s, text, "Equals Contains", s);
        Methods(s, text, "Replace", c, c);
        Methods(s, text, "Replace", s, s);
        Methods(s, text, "Replace", s, s, mode);
        Methods(s, text, "StartsWith EndsWith IndexOf LastIndexOf Equals Contains", s, mode);
        Methods(s, text, "Contains IndexOf", c, mode);
        Methods(s, text, "PadLeft PadRight", i);
        Methods(s, risk, "Remove", i);
        Methods(s, text, "PadLeft PadRight", i, c);
        Methods(s, risk, "IndexOf LastIndexOf", c, i);
        Methods(s, risk, "IndexOf LastIndexOf", c, i, i);
        Methods(s, risk, "Remove", i, i);
        Methods(s, risk, "Insert", i, s);
        Methods(s, comparison, "IndexOf LastIndexOf", s, i, mode);
        Methods(s, comparison, "IndexOf LastIndexOf", s, i, i, mode);

        // Some runtime builds implement these as constant-returning IL.
        // The result is still an implicit input of the deployed program.
        Methods("System.OperatingSystem", FrameworkRule.Effect,
            "IsAndroid IsBrowser IsFreeBSD IsIOS IsLinux IsMacCatalyst IsMacOS IsTvOS IsWasi IsWatchOS IsWindows");
        Reads("System.DateTime", "Now UtcNow Today");
        Reads("System.DateTimeOffset", "Now UtcNow");
        Reads("System.Globalization.CultureInfo", "CurrentCulture CurrentUICulture DefaultThreadCurrentCulture " +
            "DefaultThreadCurrentUICulture");
        Reads("System.Environment", "CurrentDirectory CurrentManagedThreadId ProcessId MachineName UserName ProcessorCount " +
            "WorkingSet CommandLine ExitCode ProcessPath HasShutdownStarted SystemDirectory " +
            "UserDomainName OSVersion SystemPageSize UserInteractive Is64BitOperatingSystem " +
            "Is64BitProcess NewLine StackTrace Version TickCount TickCount64");
        Reads("System.Random", "Shared");
        Reads("System.TimeZoneInfo", "Local");
        Reads("System.AppContext", "BaseDirectory TargetFrameworkName");
        Reads("System.Console", "In Out Error KeyAvailable IsInputRedirected IsOutputRedirected IsErrorRedirected " +
            "InputEncoding OutputEncoding WindowHeight WindowWidth ForegroundColor BackgroundColor " +
            "Title CursorLeft CursorTop CursorVisible BufferHeight BufferWidth CapsLock NumberLock " +
            "LargestWindowWidth LargestWindowHeight WindowTop WindowLeft");
        Reads("System.Threading.Thread", "CurrentThread CurrentPrincipal");
        Reads("System.AppDomain", "CurrentDomain");
        Reads("System.Threading.Tasks.Task", "CurrentId");
        Reads("System.Diagnostics.Debugger", "IsAttached");
        Effects("System.Console", "Write WriteLine Read ReadKey ReadLine Clear Beep SetOut SetIn SetError ResetColor " +
            "SetCursorPosition GetCursorPosition SetWindowSize SetWindowPosition OpenStandardInput " +
            "OpenStandardOutput OpenStandardError MoveBufferArea SetBufferSize");
        Effects("System.TimeZoneInfo", "GetSystemTimeZones FindSystemTimeZoneById TryFindSystemTimeZoneById ClearCachedData");
        Effects("System.AppContext", "GetData SetData TryGetSwitch SetSwitch");
        Effects("System.IO.Path", "GetRandomFileName GetTempFileName GetTempPath");
        Effects("System.IO.File", "Exists WriteAllText WriteAllLines WriteAllBytes WriteAllTextAsync WriteAllLinesAsync " +
            "WriteAllBytesAsync ReadAllText ReadAllLines ReadAllBytes ReadAllTextAsync " +
            "ReadAllLinesAsync ReadAllBytesAsync AppendAllText AppendAllTextAsync AppendAllLines " +
            "AppendAllLinesAsync Create Copy Delete Move Open OpenRead OpenWrite OpenText " +
            "GetAttributes SetAttributes GetCreationTime GetCreationTimeUtc GetLastAccessTime " +
            "GetLastAccessTimeUtc GetLastWriteTime GetLastWriteTimeUtc SetCreationTime " +
            "SetCreationTimeUtc SetLastAccessTime SetLastAccessTimeUtc SetLastWriteTime " +
            "SetLastWriteTimeUtc CreateSymbolicLink ResolveLinkTarget AppendText CreateText " +
            "ReadLines OpenHandle Replace GetUnixFileMode SetUnixFileMode AppendAllBytes " +
            "AppendAllBytesAsync ReadLinesAsync Encrypt Decrypt");
        Effects("System.IO.Directory", "Exists CreateDirectory Delete Move GetFiles GetDirectories GetCurrentDirectory " +
            "SetCurrentDirectory GetFileSystemEntries EnumerateDirectories EnumerateFiles " +
            "EnumerateFileSystemEntries GetLogicalDrives CreateTempSubdirectory GetCreationTime " +
            "GetCreationTimeUtc GetLastAccessTime GetLastAccessTimeUtc GetLastWriteTime " +
            "GetLastWriteTimeUtc SetCreationTime SetCreationTimeUtc SetLastAccessTime " +
            "SetLastAccessTimeUtc SetLastWriteTime SetLastWriteTimeUtc CreateSymbolicLink " +
            "ResolveLinkTarget");
        Effects("System.Environment", "GetEnvironmentVariable GetEnvironmentVariables SetEnvironmentVariable " +
            "GetCommandLineArgs Exit FailFast ExpandEnvironmentVariables GetFolderPath " +
            "GetLogicalDrives");
        Effects("System.Diagnostics.Stopwatch", "GetTimestamp StartNew");
        Methods("System.Diagnostics.Stopwatch", FrameworkRule.Effect, "GetElapsedTime", "System.Int64");
        Effects("System.Guid", "NewGuid CreateVersion7");
        Effects("System.GC", "GetTotalMemory GetGCMemoryInfo GetAllocatedBytesForCurrentThread GetTotalAllocatedBytes " +
            "CollectionCount Collect WaitForPendingFinalizers GetGeneration");
        Effects("System.GC", "GetTotalPauseDuration GetConfigurationVariables AddMemoryPressure RemoveMemoryPressure " +
            "ReRegisterForFinalize SuppressFinalize RefreshMemoryLimit TryStartNoGCRegion EndNoGCRegion " +
            "RegisterForFullGCNotification CancelFullGCNotification WaitForFullGCApproach WaitForFullGCComplete " +
            "RegisterNoGCRegionCallback");
        Effects("System.Threading.Thread", "Sleep Yield SpinWait GetCurrentProcessorId");
        Effects("System.Threading.Tasks.Task", "Run");
        Effects("System.Diagnostics.Debug", "Print Write WriteLine WriteIf WriteLineIf Fail");
        Reads("System.TimeProvider", "LocalTimeZone", FrameworkRule.Clock);
        Methods("System.TimeProvider", FrameworkRule.Clock, "GetUtcNow GetLocalNow GetTimestamp");
        Methods("System.TimeProvider", FrameworkRule.Clock, "CreateTimer", "System.Threading.TimerCallback",
            "System.Object", "System.TimeSpan", "System.TimeSpan");
        Methods("System.TimeProvider", FrameworkRule.Clock, "GetElapsedTime", "System.Int64");
        Methods("System.Random", FrameworkRule.Random, "Next NextInt64 NextSingle NextDouble");
        Methods("System.Random", FrameworkRule.Random, "Next", i);
        Methods("System.Random", FrameworkRule.Random, "Next", i, i);
        Methods("System.Random", FrameworkRule.Random, "NextInt64", "System.Int64");
        Methods("System.Random", FrameworkRule.Random, "NextInt64", "System.Int64", "System.Int64");
        Methods("System.Random", FrameworkRule.Random, "NextBytes", "System.Byte[]");
        Methods("System.Random", FrameworkRule.Random, "NextBytes", "System.Span{System.Byte}");
        foreach (string name in "Increment Decrement Exchange CompareExchange Add And Or".Split(' '))
            Get("System.Threading.Interlocked").StaticMutations.Add(name);
        return families;
    }
}
