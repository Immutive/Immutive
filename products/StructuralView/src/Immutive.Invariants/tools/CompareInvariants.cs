#:property PublishAot=false
// Run with .NET SDK 10+ on trusted application builds only. This executes the supplied factories.
// The application is shipped as source under tools/, never as a build target or analyzer.
#nullable enable
using System.Buffers.Binary;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using Axis = Analysis.Axis;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

const string usage = """
    dotnet run --file CompareInvariants.cs -- BEFORE.dll AFTER.dll Namespace.Model [--test FILE.cs] [--limit N] [--inputs DIR] [--explore]
    Executes trusted C# factories. Samples int, bool and their nullable variants.
    Exit 0: no difference observed (not proof); 1: examples found; 2: incomplete or invalid.
    --inputs replays captured test calls first. --explore also varies integers around test inputs or defaults.
    --test creates a new C# file that asserts the previous behavior. Review before adopting.

    dotnet run --file CompareInvariants.cs -- --analyze APP.dll Namespace.Model [Name=N | Name=MIN..MAX]... [--change Name=N | --against OTHER.dll] [--limit N]
    Enumerates int inputs (defaults to declared ranges). Limit: 4096 rows. Runs trusted, deterministic factories only.
    Compare acceptance and ordered violation codes and members only. Inputs and violations are printed.
    Exit 0: complete with a match (comparison: unchanged); 1: complete without a match (comparison: changed); 2: incomplete or invalid.

    dotnet run --file CompareInvariants.cs -- --solve APP.dll Namespace.Model [Name=N | Name=MIN..MAX]... [--minimum] [--limit N] [--z3 ABSOLUTE_PATH [--timeout-ms N]]
    Find one witness or an inclusion-minimal conflict. --minimum checks for a smallest conflict.
    Fixed scope defaults to all int values. Range attributes are rules. Budget: 4096 boxes across all searches.
    --z3 runs a trusted local Z3 executable. Limit counts queries instead of boxes. Total search timeout: 30000 ms.
    Trusted generated factories with supported integer instructions only. Exit 0: witness, 1: conflict, 2: incomplete or invalid.

    --solve APP.dll Namespace.Model --finite Name=value ... [--minimum] [--limit N] [--z3 ABSOLUTE_PATH [--timeout-ms N]]
    Supply every input. int, long, decimal, bool (true,false) and declared enum names. Comma lists or numeric
    ranges (1..3 or 4.99..5.01, equal scale). Executes real C# on every local rule tuple, including invalid inputs.
    Use total, deterministic, side-effect-free rules. Claims hold only on this grid. Exit codes as above.
    --limit caps total rule rows and separately boxes or Z3 queries (default 65536; at most 1000000 rows).
    """;
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return 0;
}

try
{
    if (args.Length < 3) throw new ArgumentException(usage);
    if (args[0] == "--solve") return Solver.Run(args);
    if (args[0] == "--analyze") return Analysis.Run(args);
    int limit = 4096;
    string? output = null, directory = null;
    bool explore = false;
    var seen = new HashSet<string>();
    for (int i = 3; i < args.Length;)
    {
        string option = args[i++];
        if (!seen.Add(option)) throw new ArgumentException(usage);
        if (option == "--explore") { explore = true; continue; }
        if (i == args.Length) throw new ArgumentException(usage);
        string value = args[i++];
        switch (option)
        {
            case "--inputs": directory = value; break;
            case "--test": output = value; break;
            case "--limit" when int.TryParse(value, out limit) && limit > 0: break;
            default: throw new ArgumentException(usage);
        }
    }

    var before = new Factory(args[0], args[2]);
    var after = new Factory(args[1], args[2]);
    if (!before.Inputs.SequenceEqual(after.Inputs))
        throw new NotSupportedException("Input names, order or types changed. Check positional callers before comparing.");
    Build.WarnIfSame(args[0], args[1]);
    var axes = before.Inputs.Select((p, i) => Samples.Values(p.Type, before.Ranges[i], after.Ranges[i],
        before.Hints[p.Name].Concat(after.Hints[p.Name]))).ToArray();
    var examples = new Dictionary<string, Example>();
    int count = 0, differences = 0;
    var tests = new TestInputs(directory, before);
    var visited = directory != null || explore ? new HashSet<string>() : null;
    bool truncated = false;
    if (tests.Limited) Console.WriteLine("Capture limit reached. The test inputs are incomplete.");
    if (directory != null) Console.WriteLine($"Captured {tests.Count} distinct test inputs for {before.ModelName}.");
    foreach (var (input, source) in tests.Candidates(axes, before, explore))
    {
        if (visited != null && !visited.Add(TestInputs.Key(input))) continue;
        if (count == limit) { truncated = true; break; }
        var oldResult = before.Call(input);
        var newResult = after.Call(input);
        count++;
        if (oldResult.SameAs(newResult)) continue;
        differences++;
        string kind = oldResult.Accepted ? "Newly rejected" :
            newResult.Accepted ? "Newly accepted" : "Different violations";
        if (!examples.TryGetValue(kind, out var first))
            examples.Add(kind, new(input, oldResult, newResult, source));
        else if (!first.HasOtherViolations &&
                 (!first.Before.SameAs(oldResult) || !first.After.SameAs(newResult)))
            first.HasOtherViolations = true;
    }

    foreach (var (kind, example) in examples)
    {
        if (!before.Call(example.Input).SameAs(example.Before) ||
            !after.Call(example.Input).SameAs(example.After))
            throw new InvalidOperationException("Factory results changed on replay. Check determinism.");
        var values = before.Inputs.Select((p, i) => p.Name + " = " + Samples.Literal(example.Input[i]));
        Console.WriteLine($"{kind}: {args[2]}({string.Join(", ", values)})");
        if (visited != null) Console.WriteLine($"  source: {example.Source}");
        Console.WriteLine($"  before: {example.Before.Description}");
        Console.WriteLine($"  after:  {example.After.Description}");
        if (example.HasOtherViolations)
            Console.WriteLine("  Other samples in this category have different violations. Review those differences too.");
    }
    Console.WriteLine($"Sampled {count} inputs; {differences} differences; {examples.Count} representative examples. " +
        (truncated ? "Sample limit reached. " : "") + "Sampling does not prove equivalence.");
    if (examples.Count == 0) return truncated || tests.Limited ? 2 : 0;
    if (output != null)
    {
        var code = Regression.Source(args[2], examples.Values);
        using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        file.Write(Encoding.UTF8.GetBytes(code));
        Console.WriteLine($"Created {output}. Call InvariantRegression.Run() from a test. Review the baseline.");
    }
    return 1;
}
catch (Exception ex)
{
    string operation = args.FirstOrDefault() == "--solve" ? "Search" : "Comparison";
    Console.Error.WriteLine($"{operation} incomplete: {ex.GetBaseException().Message}");
    return 2;
}

sealed record Failure(string Code, string[] Members);
sealed record Observation(bool Accepted, Failure[] Errors)
{
    internal bool SameAs(Observation other)
    {
        if (Accepted != other.Accepted || Errors.Length != other.Errors.Length) return false;
        for (int i = 0; i < Errors.Length; i++)
            if (Errors[i].Code != other.Errors[i].Code ||
                !Errors[i].Members.AsSpan().SequenceEqual(other.Errors[i].Members)) return false;
        return true;
    }

    internal string Description => Accepted ? "accepted" : "rejected " + JsonSerializer.Serialize(Errors);
}
sealed record Example(object?[] Input, Observation Before, Observation After, string Source)
{
    internal bool HasOtherViolations { get; set; }
}

// Resolve dependencies separately, even if the two builds have identical assembly names.
sealed class Build(string path) : AssemblyLoadContext
{
    internal static void WarnIfSame(string first, string second)
    {
        if (SameContents(first, second))
            Console.WriteLine("The two application DLLs have identical bytes. If you expected a change, rebuild and check both paths. Dependencies may differ.");
    }

    // Equal application bytes say nothing about the resolved dependencies. Still run both factories.
    static bool SameContents(string first, string second)
    {
        using var left = File.OpenRead(first);
        using var right = File.OpenRead(second);
        if (left.Length != right.Length) return false;
        Span<byte> a = stackalloc byte[4096];
        Span<byte> b = stackalloc byte[4096];
        int count;
        while ((count = left.Read(a)) != 0)
        {
            right.ReadExactly(b[..count]);
            if (!a[..count].SequenceEqual(b[..count])) return false;
        }
        return right.ReadByte() == -1;
    }

    readonly AssemblyDependencyResolver resolver = new(path);
    protected override Assembly? Load(AssemblyName name)
    {
        var file = resolver.ResolveAssemblyToPath(name);
        return file == null ? null : LoadFromAssemblyPath(file);
    }
}

sealed class Factory
{
    readonly MethodInfo create;
    internal Type Model => create.DeclaringType!;
    readonly PropertyInfo code, members;
    internal string? AssemblyName => create.DeclaringType!.Assembly.GetName().Name;
    internal string? ModelName => create.DeclaringType!.FullName;
    internal (string Name, Type Type)[] Inputs { get; }
    internal (int Min, int Max)?[] Ranges { get; }

    ILookup<string, int>? hints;
    internal ILookup<string, int> Hints => hints ??= ReadHints(Model);

    internal Factory(string file, string name)
    {
        var path = Path.GetFullPath(file);
        var type = new Build(path).LoadFromAssemblyPath(path).GetType(name, throwOnError: true)!;
        if (type.FullName != name || type.IsNested || type.IsGenericType ||
            !type.CustomAttributes.Any(a => a.AttributeType.FullName == "Immutive.Invariants.GenerateInvariantFactoryAttribute"
                && a.AttributeType.Assembly.GetName().Name == "Immutive.Invariants"))
            throw new NotSupportedException($"Expected a generated invariant factory on {name}.");
        create = type.GetMethod("TryCreate", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            ?? throw new MissingMethodException(name, "TryCreate");
        var p = create.GetParameters();
        if (p.Length < 3 || create.ReturnType != typeof(bool) || !p[^2].IsOut || !p[^1].IsOut ||
            p[^2].ParameterType != type.MakeByRefType() ||
            p[^1].ParameterType.GetElementType() is not { IsGenericType: true } errors ||
            errors.GetGenericTypeDefinition() != typeof(IReadOnlyList<>) ||
            errors.GenericTypeArguments[0].FullName != "Immutive.Invariants.Violation")
            throw new NotSupportedException("Unsupported TryCreate signature.");
        var violation = errors.GenericTypeArguments[0];
        code = violation.GetProperty("Code")!;
        members = violation.GetProperty("Members")!;
        Inputs = p[..^2].Select(x => (x.Name!, x.ParameterType)).ToArray();
        Ranges = Inputs.Select(x => Range(type.GetProperty(x.Name)!)).ToArray();
    }

    static ILookup<string, int> ReadHints(Type type) =>
        (from method in type.GetMethods(BindingFlags.Static | BindingFlags.Public |
                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
         from attr in method.CustomAttributes
         where attr.AttributeType.FullName == "Immutive.Invariants.InvariantAttribute"
         from value in RuleConstants.Read(method).Distinct().Take(16)
         from member in (IList<CustomAttributeTypedArgument>)attr.ConstructorArguments[0].Value!
         select (Name: (string)member.Value!, value)).ToLookup(x => x.Name, x => x.value);

    static (int, int)? Range(PropertyInfo property)
    {
        var a = property.CustomAttributes.SingleOrDefault(a =>
            a.AttributeType.FullName == "System.ComponentModel.DataAnnotations.RangeAttribute");
        if (a == null) return null;
        if (a.ConstructorArguments is [{ Value: int lo }, { Value: int hi }] && lo <= hi) return (lo, hi);
        throw new NotSupportedException($"Unsupported range on {property.Name}.");
    }

    internal Observation Call(object?[] input)
    {
        object?[] args = [..input, null, null];
        bool accepted = (bool)create.Invoke(null, args)!;
        var failures = ((IEnumerable)args[^1]!).Cast<object>().Select(x =>
            new Failure((string)code.GetValue(x)!, ((IEnumerable<string>)members.GetValue(x)!).ToArray())).ToArray();
        if (accepted != (args[^2] != null) || accepted != (failures.Length == 0))
            throw new InvalidOperationException("Inconsistent TryCreate result.");
        return new(accepted, failures);
    }
}

// Use integer operands only as hints. The two real factories decide every outcome.
// Walk whole instructions so metadata tokens, branch offsets and switch tables never become literals.
static class RuleConstants
{
    static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(op => op.Value);

    internal static IEnumerable<int> Read(MethodInfo rule)
    {
        byte[] il = rule.GetMethodBody()?.GetILAsByteArray() ?? [];
        int Integer(int i) => BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i));
        for (int i = 0; i < il.Length;)
        {
            int key = il[i++];
            if (key == 0xfe) key = 0xfe00 | il[i++];
            if (!Codes.TryGetValue(unchecked((short)key), out var op)) yield break;
            if (op == OpCodes.Ldc_I4) yield return Integer(i);
            else if (op == OpCodes.Ldc_I4_S) yield return unchecked((sbyte)il[i]);
            else if (key >= OpCodes.Ldc_I4_M1.Value && key <= OpCodes.Ldc_I4_8.Value)
                yield return key - OpCodes.Ldc_I4_0.Value;

            i = checked(i + (op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * Integer(i),
                _ => 4
            }));
        }
    }
}

// Captures are suggestions, never expectations. Each candidate is evaluated against
// both application builds. Use a stable order even with parallel test hosts.
sealed class TestInputs
{
    readonly SortedDictionary<string, object?[]> rows = new(StringComparer.Ordinal);
    internal bool Limited { get; private set; }
    internal int Count => rows.Count;
    internal static string Key(object?[] row) => string.Join(",", row.Select(Samples.Literal));

    public TestInputs(string? directory, Factory before)
    {
        if (directory == null) return;
        string signature = string.Join(",", before.Inputs.Select(p => p.Name + ":" + Tag(p.Type)));
        foreach (var path in Directory.EnumerateFiles(directory, "immutive-*.jsonl"))
        {
            bool matched = false;
            foreach (string line in File.ReadLines(path))
            {
                using var data = JsonDocument.Parse(line);
                var row = data.RootElement;
                if (row.ValueKind == JsonValueKind.Null)
                {
                    Limited |= matched;
                    continue;
                }
                if (row.GetArrayLength() != 4) throw new InvalidDataException("Invalid input record.");
                if (row[0].GetString() != before.AssemblyName || row[1].GetString() != before.ModelName) continue;
                if (row[2].GetString() != signature || row[3].GetArrayLength() != before.Inputs.Length)
                    throw new InvalidDataException("Recorded parameter names, order or types do not match.");
                matched = true;
                var values = before.Inputs.Select((p, i) => Read(row[3][i], p.Type)).ToArray();
                rows.TryAdd(Key(values), values);
            }
        }
        if (rows.Count == 0)
            throw new InvalidDataException("No inputs for this assembly and model. Check the capture build and directory.");
    }

    static string Tag(Type type) => Nullable.GetUnderlyingType(type) is { } inner ? Tag(inner) + "?" :
        type == typeof(int) ? "int" : type == typeof(bool) ? "bool" : throw new NotSupportedException();

    static object? Read(JsonElement item, Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            if (item.ValueKind == JsonValueKind.Null) return null;
            type = inner;
        }
        if (type == typeof(int)) return item.GetInt32();
        return item.GetBoolean();
    }

    internal IEnumerable<(object?[] Input, string Source)> Candidates(object?[][] axes, Factory before, bool explore)
    {
        foreach (var row in rows.Values) yield return (row, "recorded");
        foreach (var row in Samples.Product(axes)) yield return (row, "standard");
        if (!explore) yield break;

        var contexts = rows.Values.Where(row => !row.Where((v, i) =>
            before.Ranges[i] is { } range && v is int n && (n < range.Min || n > range.Max)).Any());
        // Keep real surrounding values where available. Also provide a control without test data.
        var fallback = axes.Select((axis, i) => before.Ranges[i] is { } r ? (object)r.Min : axis[0]).ToArray();
        foreach (var row in contexts.DefaultIfEmpty(fallback))
        {
            string source = ReferenceEquals(row, fallback) ? "explored from defaults" : "explored from tests";
            for (int i = 0; i < row.Length; i++)
            {
                if (row[i] is not int n) continue;
                // Move one input, and try the equality boundary with other integers
                // while preserving the rest of the original tuple.
                foreach (int value in Sweep(n, before.Ranges[i]))
                {
                    var next = (object?[])row.Clone();
                    next[i] = value;
                    yield return (next, source);
                    for (int j = i + 1; j < row.Length; j++)
                    {
                        if (row[j] is not int || before.Ranges[j] != before.Ranges[i]) continue;
                        var pair = (object?[])next.Clone();
                        pair[j] = value;
                        yield return (pair, source);
                    }
                }
            }
        }
    }

    static IEnumerable<int> Sweep(int n, (int Min, int Max)? bounds)
    {
        if (n > int.MinValue) yield return n - 1;
        if (n < int.MaxValue) yield return n + 1;
        if (bounds is { } r && (long)r.Max - r.Min < 128)
            for (long i = r.Min; i <= r.Max; i++) yield return (int)i;
    }
}

static class Samples
{
    internal static string Literal(object? value) => value switch
    {
        null => "null", true => "true", false => "false",
        int n => n.ToString(CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException()
    };

    internal static object?[] Values(Type type, (int Min, int Max)? old, (int Min, int Max)? current,
                                    IEnumerable<int> hints)
    {
        var values = new List<object?>();
        if (Nullable.GetUnderlyingType(type) is { } inner) { values.Add(null); type = inner; }
        if (type == typeof(bool)) return [..values, false, true];
        if (type != typeof(int)) throw new NotSupportedException($"Unsupported input type: {type}.");
        void Near(int n)
        {
            values.Add(n);
            if (n > int.MinValue) values.Add(n - 1);
            if (n < int.MaxValue) values.Add(n + 1);
        }
        Near(0);
        foreach (var range in new[] { old, current })
        {
            if (range is not { } bounds) continue;
            Near(bounds.Min);
            Near(bounds.Max);
            if ((long)bounds.Max - bounds.Min <= 8)
                for (long i = bounds.Min; i <= bounds.Max; i++) values.Add((int)i);
        }
        foreach (int hint in hints.Distinct()) Near(hint);
        values.AddRange([int.MinValue, int.MaxValue]);
        return values.Distinct().ToArray();
    }

    internal static IEnumerable<object?[]> Product(object?[][] axes)
    {
        // Start near equal inputs so a budget cut cannot freeze all the leading axes at zero.
        int diagonal = axes.Min(a => a.Length);
        for (int i = 0; i < diagonal; i++) yield return axes.Select(a => a[i]).ToArray();
        // Vary each input before spending the remaining budget on the Cartesian product.
        if (axes.Length == 1) yield break;
        for (int i = 1; i < axes.Max(a => a.Length); i++)
            for (int j = 0; j < axes.Length; j++)
                if (i < axes[j].Length)
                    yield return axes.Select((a, k) => a[k == j ? i : 0]).ToArray();
        var indices = new int[axes.Length];
        while (true)
        {
            if (indices.Any(i => i != indices[0]) && indices.Count(i => i != 0) > 1)
                yield return axes.Select((a, i) => a[indices[i]]).ToArray();
            int k = indices.Length - 1;
            while (k >= 0 && ++indices[k] == axes[k].Length) indices[k--] = 0;
            if (k < 0) yield break;
        }
    }
}

static class Regression
{
    static string Identifier(string s)
    {
        if (s.Length == 0 || char.IsDigit(s[0]) || s.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
            throw new NotSupportedException("Unsupported C# identifier in the model name.");
        return "@" + s;
    }

    internal static string Source(string name, IEnumerable<Example> examples)
    {
        string type = "global::" + string.Join(".", name.Split('.').Select(Identifier));
        var s = new StringBuilder("""
            // Recorded from the previous build. Review the behavior before adopting it.
            internal static class InvariantRegression
            {
                internal static void Run()
                {
            """).AppendLine();
        foreach (var ex in examples)
        {
            var args = string.Join(", ", ex.Input.Select(Samples.Literal));
            var errors = ex.Before.Errors;
            s.AppendLine("        {")
             .AppendLine($"            var ok = {type}.TryCreate({args}, out var value, out var errors);")
             .AppendLine($"            if (ok != {Samples.Literal(ex.Before.Accepted)} || (value is not null) != ok || errors.Count != {errors.Length}");
            for (int i = 0; i < errors.Length; i++)
            {
                var failure = errors[i];
                s.AppendLine($"                || errors[{i}].Code != {JsonSerializer.Serialize(failure.Code)}")
                 .AppendLine($"                || errors[{i}].Members.Count != {failure.Members.Length}");
                for (int j = 0; j < failure.Members.Length; j++)
                    s.AppendLine($"                || errors[{i}].Members[{j}] != {JsonSerializer.Serialize(failure.Members[j])}");
            }
            s.AppendLine("               )")
             .AppendLine($"                throw new global::System.InvalidOperationException(\"Invariant changed: {type}({args})\");")
             .AppendLine("        }");
        }
        return s.AppendLine("    }").AppendLine("}").ToString();
    }
}

// Use the actual generated factory as the decision procedure, including for arithmetic
// and helper calls. Never infer feasibility between the observed points.
static class Analysis
{
    internal readonly record struct Axis(int Min, int Max)
    {
        public override string ToString() => Min == Max ? $"{Min}" : $"{Min}..{Max}";

        internal static (string Name, Axis Values) Parse(string assignment)
        {
            var parts = assignment.Split('=', 2);
            if (parts.Length == 2 && parts[0].Length > 0)
            {
                var ends = parts[1].Split("..", StringSplitOptions.None);
                if (ends.Length <= 2 &&
                    int.TryParse(ends[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int min) &&
                    int.TryParse(ends[^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int max) &&
                    min <= max) return (parts[0], new Axis(min, max));
            }
            throw new ArgumentException($"Expected Name=N or Name=MIN..MAX, got '{assignment}'.");
        }
    }

    internal static int Run(string[] args)
    {
        int limit = 4096;
        string? change = null, against = null;
        var specified = new Dictionary<string, Axis>();
        var seen = new HashSet<string>();
        for (int i = 3; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                var (name, values) = Axis.Parse(arg);
                if (!specified.TryAdd(name, values)) throw new ArgumentException($"Repeated input: {name}.");
                continue;
            }
            if (!seen.Add(arg) || ++i == args.Length) throw new ArgumentException($"Repeated or incomplete {arg}.");
            switch (arg)
            {
                case "--limit" when int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                    && limit > 0: break;
                case "--change": change = args[i]; break;
                case "--against": against = args[i]; break;
                default: throw new ArgumentException($"Unknown option or invalid value for {arg}.");
            }
        }
        if (change != null && against != null) throw new ArgumentException("Use either --change or --against.");
        var factory = new Factory(args[1], args[2]);
        var other = against == null ? factory : new Factory(against, args[2]);
        if (!factory.Inputs.SequenceEqual(other.Inputs))
            throw new NotSupportedException("Input names, order or types changed.");
        if (against != null) Build.WarnIfSame(args[1], against);
        var axes = factory.Inputs.Select((p, i) =>
        {
            if (p.Type != typeof(int)) throw new NotSupportedException($"Analysis requires int inputs: {p.Name}.");
            if (specified.Remove(p.Name, out var values)) return values;
            if (factory.Ranges[i] is not { } a || other.Ranges[i] is not { } b)
                throw new ArgumentException($"Missing range. Supply {p.Name}=MIN..MAX or a fixed value.");
            return new Axis(Math.Min(a.Min, b.Min), Math.Max(a.Max, b.Max));
        }).ToArray();
        if (specified.Count > 0) throw new ArgumentException($"Unknown input: {specified.Keys.First()}.");
        var alternative = axes.ToArray();
        if (change != null)
        {
            var (name, value) = Axis.Parse(change);
            int index = Array.FindIndex(factory.Inputs, p => p.Name == name);
            if (index < 0 || axes[index].Min != axes[index].Max || value.Min != value.Max)
                throw new ArgumentException($"--change requires a fixed input on both sides: {name}.");
            alternative[index] = value;
        }

        bool compare = change != null || against != null;
        return Enumerate(factory, axes, other, alternative, compare, limit);
    }

    sealed record Point(object?[] Values, Observation Outcome);
    sealed class Change(Point before, Point after)
    {
        internal readonly Point Before = before, After = after;
        internal int Count;
    }

    static int Enumerate(Factory factory, Axis[] axes, Factory other, Axis[] alternative, bool compare, int limit)
    {
        int[] varying = [.. Enumerable.Range(0, axes.Length).Where(i => axes[i].Min != axes[i].Max)];
        int axis = varying.Length == 1 ? varying[0] : -1;
        var before = new Summary(factory, axes, axis);
        var after = compare ? new Summary(other, alternative, axis) : null;
        var differences = new Dictionary<string, Change>();
        int count = 0;
        bool more;
        do
        {
            var left = before.Visit();
            if (after != null)
            {
                var right = after.Visit();
                if (!left.SameAs(right))
                {
                    string kind = left.Accepted ? "Newly rejected" : right.Accepted ? "Newly accepted" : "Different violations";
                    if (!differences.TryGetValue(kind, out var d))
                        differences.Add(kind, d = new(new([..before.Input], left), new([..after.Input], right)));
                    d.Count++;
                }
            }
            count++;
            more = before.Advance();
            after?.Advance();
        } while (more && count < limit);

        // Verify displayed examples again before printing any result.
        before.Replay();
        after?.Replay();
        foreach (var d in differences.Values)
        {
            Check(factory, d.Before.Values, d.Before.Outcome);
            Check(other, d.After.Values, d.After.Outcome);
        }
        Console.WriteLine($"{factory.ModelName} - " + (more
            ? $"Incomplete: {count} inputs (limit reached, prefix only)."
            : $"Complete: {count} inputs in the displayed scope."));
        before.Print(after == null ? "Scope" : "Before");
        if (after != null)
        {
            after.Print("After");
            Console.WriteLine($"Changed outcomes: {differences.Values.Sum(d => d.Count)}");
            foreach (var (kind, d) in differences)
            {
                Console.WriteLine($"{kind}: {d.Count} (one example)");
                Console.WriteLine($"  Before ({before.Show(d.Before.Values)}): {d.Before.Outcome.Description}");
                Console.WriteLine($"  After ({after.Show(d.After.Values)}): {d.After.Outcome.Description}");
            }
        }
        if (more) return 2;
        if (after == null) return before.Accepted == 0 ? 1 : 0;
        return differences.Count > 0 ? 1 : 0;
    }

    static void Check(Factory factory, object?[] input, Observation expected)
    {
        if (!factory.Call(input).SameAs(expected))
            throw new InvalidOperationException("Factory results changed on replay. Check determinism.");
    }

    sealed class Summary(Factory factory, Axis[] axes, int axis)
    {
        const int DisplayLimit = 12;
        readonly List<Axis> runs = [];
        readonly List<Group> groups = [];
        int unlisted, rejected;
        bool clipped;
        object?[]? first;
        internal readonly object?[] Input = [..axes.Select(v => (object?)v.Min)];
        internal int Accepted { get; private set; }
        sealed class Group(Observation result, object?[] example)
        {
            internal readonly Observation Result = result;
            internal readonly object?[] Example = example;
            internal int Count;
        }

        internal Observation Visit()
        {
            var result = factory.Call(Input);
            if (result.Accepted)
            {
                first ??= [..Input];
                Accepted++;
                if (axis >= 0 && !clipped)
                {
                    int n = (int)Input[axis]!;
                    if (runs.Count > 0 && runs[^1].Max == (long)n - 1)
                        runs[^1] = new(runs[^1].Min, n);
                    else if (runs.Count < DisplayLimit) runs.Add(new(n, n));
                    else clipped = true;
                }
            }
            else
            {
                rejected++;
                var group = groups.Find(g => g.Result.SameAs(result));
                if (group == null && groups.Count < DisplayLimit) groups.Add(group = new(result, [..Input]));
                if (group == null) unlisted++;
                else group.Count++;
            }
            return result;
        }

        // Mixed-radix counter, last input fastest. No range length or product can overflow.
        internal bool Advance()
        {
            for (int i = axes.Length - 1; i >= 0; i--)
            {
                int n = (int)Input[i]!;
                if (n < axes[i].Max) { Input[i] = n + 1; return true; }
                if (n != axes[i].Min) Input[i] = axes[i].Min;
            }
            return false;
        }

        internal void Replay()
        {
            if (first != null) Check(factory, first, new(true, []));
            foreach (var group in groups) Check(factory, group.Example, group.Result);
        }

        internal string Show<T>(T[] row) =>
            string.Join(", ", factory.Inputs.Select((p, i) => $"{p.Name}={row[i]}"));

        internal void Print(string label)
        {
            Console.WriteLine($"{label} ({Show(axes)}): accepted {Accepted}, rejected {rejected}");
            if (first != null) Console.WriteLine($"  First accepted: {Show(first)}");
            if (runs.Count != 0)
                Console.WriteLine($"  Accepted {factory.Inputs[axis].Name}: {string.Join(", ", runs)}" +
                    (clipped ? ", ... (more intervals omitted)" : ""));
            foreach (var group in groups)
                Console.WriteLine($"  {group.Count} x {group.Result.Description} (example: {Show(group.Example)})");
            if (unlisted != 0) Console.WriteLine($"  Other rejection patterns: {unlisted} inputs (details omitted)");
        }
    }
}

// Search a conjunction over a fixed input box. An omitted input has the full
// Int32 domain. A declared Range is a removable rule, never an implicit premise.
sealed class Solver(Factory factory, Axis[] scope, int limit, string? executable, int timeout)
{
    static readonly Axis All = new(int.MinValue, int.MaxValue);
    static Axis Point(int n) => new(n, n);
    readonly Z3? z3 = executable == null ? null : new(executable, timeout);
    readonly Grid? grid;

    Solver(Factory factory, Grid grid, int limit, string? executable, int timeout)
        : this(factory, grid.Indices, limit, executable, timeout) => this.grid = grid;

    Rule[] allRules = [];
    int visited;
    string Statistics => z3 == null ? $"Boxes checked: {visited}" : $"Z3 queries: {visited}";

    internal static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var factory = new Factory(args[1], args[2]);
        if (factory.Inputs.Length > 64) throw new NotSupportedException("--solve supports up to 64 inputs.");
        var seen = new HashSet<string>();
        var assignments = new List<string>();
        bool minimum = false, finite = false;
        int limit = 4096, timeout = 30000;
        string? executable = null;
        for (int i = 3; i < args.Length; i++)
        {
            string option = args[i];
            if (option.StartsWith("--", StringComparison.Ordinal))
            {
                if (!seen.Add(option)) throw new ArgumentException($"Repeated option: {option}.");
                if (option == "--minimum") { minimum = true; continue; }
                if (option == "--finite") { finite = true; continue; }
                if (++i == args.Length) throw new ArgumentException($"Missing value for {option}.");
                switch (option)
                {
                    case "--limit": limit = Positive(option, args[i]); break;
                    case "--timeout-ms": timeout = Positive(option, args[i]); break;
                    case "--z3":
                        executable = args[i];
                        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
                            (OperatingSystem.IsWindows() && !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                            throw new ArgumentException("Use --z3 with the absolute path of a trusted Z3 executable.");
                        break;
                    default: throw new ArgumentException($"Unknown option: {option}.");
                }
                continue;
            }
            assignments.Add(option);
        }
        if (executable == null && seen.Contains("--timeout-ms"))
            throw new ArgumentException("--timeout-ms requires --z3.");
        if (finite)
        {
            if (!seen.Contains("--limit")) limit = 65536;
            var grid = new Grid(factory, assignments, limit);
            return new Solver(factory, grid, limit, executable, timeout).Report(minimum);
        }
        if (factory.Inputs.Any(x => x.Type != typeof(int)))
            throw new NotSupportedException("--solve requires at most 64 int inputs. Use --finite for explicit typed domains.");
        var scope = Enumerable.Repeat(All, factory.Inputs.Length).ToArray();
        foreach (string assignment in assignments)
        {
            var (name, axis) = Axis.Parse(assignment);
            int index = Array.FindIndex(factory.Inputs, p => p.Name == name);
            if (index < 0 || !seen.Add(name)) throw new ArgumentException($"Unknown or repeated input: {name}.");
            scope[index] = axis;
        }
        return new Solver(factory, scope, limit, executable, timeout).Report(minimum);

        static int Positive(string option, string value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0
                ? n : throw new ArgumentException($"Expected a positive integer for {option}.");
    }

    sealed record Rule(string Name, string Code, int[] Inputs, Axis? Range, Func<Axis[], Axis> Test,
        Func<object[], bool> Check, string? Smt = null);
    sealed record Term(Func<Axis[], Axis> Eval, string? Smt);

    IEnumerable<Rule> ReadRules()
    {
        for (int i = 0; i < scope.Length; i++)
        {
            if (factory.Ranges[i] is not { } r) continue;
            var property = factory.Model.GetProperty(factory.Inputs[i].Name)!;
            if (!property.CustomAttributes.Any(a =>
                a.AttributeType == typeof(System.ComponentModel.DataAnnotations.RangeAttribute) && a.NamedArguments.Count == 0))
                throw new NotSupportedException($"Unsupported range: {property.Name}.");
            int index = i;
            string name = $"Range({property.Name})";
            bool Check(object[] values) => (int)values[0] >= r.Min && (int)values[0] <= r.Max;
            Axis Test(Axis[] box)
            {
                var a = box[index];
                return Truth(a.Min >= r.Min && a.Max <= r.Max, a.Max < r.Min || a.Min > r.Max);
            }
            // Numeric attribute bounds cannot be intersected with grid indices.
            var term = grid?.Compile(name, [i], Check, z3) ?? new Term(Test, null);
            yield return new(name, "RangeAttribute", [i], grid == null ? new Axis(r.Min, r.Max) : null,
                term.Eval, Check, term.Smt);
        }

        var type = factory.Model;
        var library = type.CustomAttributes.Single(a =>
            a.AttributeType.FullName == "Immutive.Invariants.GenerateInvariantFactoryAttribute").AttributeType.Assembly;
        var invariant = library.GetType("Immutive.Invariants.InvariantAttribute", throwOnError: true);
        foreach (var method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Static |
                                               BindingFlags.Public | BindingFlags.NonPublic))
        {
            var rule = method.CustomAttributes.SingleOrDefault(a => a.AttributeType == invariant);
            if (rule == null) continue;
            var names = (IList<CustomAttributeTypedArgument>)rule.ConstructorArguments.Single().Value!;
            var inputs = names.Select(n => Array.FindIndex(factory.Inputs, p => p.Name == (string)n.Value!)).ToArray();
            if (method.IsSpecialName || method.Name.Contains('<') || method.IsGenericMethod ||
                inputs.Length == 0 || inputs.Contains(-1) || method.ReturnType != typeof(bool) ||
                !method.GetParameters().Select(p => p.ParameterType).SequenceEqual(inputs.Select(i => factory.Inputs[i].Type)))
                throw new NotSupportedException($"Unsupported signature: {method.Name}.");
            var code = rule.NamedArguments.FirstOrDefault(a => a.MemberName == "Code").TypedValue.Value as string;
            bool Check(object[] values) => (bool)method.Invoke(null, values)!;
            var term = grid?.Compile(method.Name, inputs, Check, z3) ?? ReadTest(method, inputs);
            yield return new(method.Name, code ?? method.Name, inputs, null, term.Eval, Check, term.Smt);
        }
    }

    // A grid coordinate is always an index, never a scaled approximation of a CLR value.
    // Evaluate each declaration on its own inputs. Independent inputs do not multiply its cost.
    sealed class Grid
    {
        readonly Domain[] domains;
        readonly string[] names;
        readonly int capacity;
        internal int Rows { get; private set; }
        internal Axis[] Indices => domains.Select(d => new Axis(0, d.Count - 1)).ToArray();
        internal string Description { get; }

        internal Grid(Factory factory, List<string> assignments, int limit)
        {
            capacity = Math.Min(limit, 1_000_000);
            names = factory.Inputs.Select(p => p.Name).ToArray();
            domains = new Domain[names.Length];
            foreach (string assignment in assignments)
            {
                var parts = assignment.Split('=', 2);
                int i = Array.IndexOf(names, parts[0]);
                if (parts.Length != 2 || i < 0 || domains[i] != null)
                    throw new ArgumentException($"Expected one assignment per input, got '{assignment}'.");
                try { domains[i] = Domain.Parse(factory.Inputs[i].Type, parts[1], capacity); }
                catch (Exception ex) when (ex is ArgumentException or OverflowException or NotSupportedException)
                {
                    throw new ArgumentException($"{names[i]}: {ex.Message}");
                }
            }
            int missing = Array.IndexOf(domains, null);
            if (missing >= 0) throw new ArgumentException($"--finite requires an explicit domain for {names[missing]}.");
            Description = string.Join(", ", assignments);
        }

        internal object[] Values(int[] row) => row.Select((n, i) => domains[i][n]).ToArray();
        internal string Show(object[] row) =>
            string.Join(", ", row.Select((v, i) => $"{names[i]}={domains[i].Display(v)}"));

        internal Term Compile(string name, int[] inputs, Func<object[], bool> check, Z3? solver)
        {
            int[] fields = inputs.Distinct().ToArray();
            int length = 1;
            foreach (int i in fields)
            {
                if (length > (capacity - Rows) / domains[i].Count)
                    throw new InvalidOperationException($"Rule rows exceed {capacity} at {name}. Narrow the input domains.");
                length *= domains[i].Count;
            }
            Rows += length;
            var args = new object[inputs.Length];
            var row = new object[domains.Length];
            var prefix = new int[length + 1];
            for (int key = 0; key < length; key++)
            {
                if ((key & 255) == 0) solver?.Remaining();
                int rest = key;
                for (int j = fields.Length - 1; j >= 0; j--)
                {
                    int i = fields[j];
                    row[i] = domains[i][rest % domains[i].Count];
                    rest /= domains[i].Count;
                }
                for (int j = 0; j < inputs.Length; j++) args[j] = row[inputs[j]];
                try { prefix[key + 1] = prefix[key] + (check(args) ? 1 : 0); }
                catch (TargetInvocationException ex)
                {
                    throw new InvalidOperationException($"Rule {name} threw {ex.GetBaseException().GetType().Name} at " +
                        string.Join(", ", fields.Select(i => $"{names[i]}={domains[i].Display(row[i])}")));
                }
            }

            Axis Test(Axis[] box)
            {
                // The first and last keys enclose the box, possibly with extra rows.
                // Only a uniform interval can decide a box. A point is always exact.
                int first = 0, last = 0;
                foreach (int i in fields)
                {
                    first = first * domains[i].Count + box[i].Min;
                    last = last * domains[i].Count + box[i].Max;
                }
                int passing = prefix[last + 1] - prefix[first];
                return Truth(passing == last - first + 1, passing == 0);
            }

            return new(Test, solver == null ? null : Predicate(fields, prefix));
        }

        // The row count is bounded below 2^32. Flattening the domain indices in
        // BV32 is exact. Z3 receives only generated indices and runs of accepted keys.
        string Predicate(int[] fields, int[] prefix)
        {
            string key = $"x{fields[0]}";
            foreach (int i in fields.Skip(1))
                key = $"(bvadd (bvmul {key} {Z3.Literal(domains[i].Count)}) x{i})";
            if (prefix[^1] == 0) return Z3.Literal(0);
            if (prefix[^1] == prefix.Length - 1) return Z3.Literal(1);
            var result = new StringBuilder($"(let ((k {key})) (ite (or");
            for (int i = 0; i < prefix.Length - 1; i++)
            {
                if (prefix[i] == prefix[i + 1]) continue;
                int first = i;
                while (i + 2 < prefix.Length && prefix[i + 2] > prefix[i + 1]) i++;
                result.Append(i == first ? $" (= k {Z3.Literal(i)})"
                    : $" (and (bvule {Z3.Literal(first)} k) (bvule k {Z3.Literal(i)}))");
            }
            return result.Append(") #x00000001 #x00000000))").ToString();
        }
    }


    // Interpret only straight-line, side-effect-free int expressions from trusted
    // C# builds. Decode *every* rule before pruning, even if a range alone fails.
    Term ReadTest(MethodInfo method, int[] inputs)
    {
        var body = method.GetMethodBody();
        if (body?.GetILAsByteArray() is not { Length: <= 512 } il || body.ExceptionHandlingClauses.Count != 0)
            throw new NotSupportedException($"Unsupported body: {method.Name}.");
        var stack = new Stack<Term>();
        for (int i = 0; i < il.Length;)
        {
            int key = il[i++];
            if (key == 0xfe) key = 0xfe00 | il[i++];
            var op = (ILOpCode)key;
            switch (op)
            {
                case ILOpCode.Nop: break;
                case >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3:
                case ILOpCode.Ldarg_s:
                    int index = inputs[op == ILOpCode.Ldarg_s ? il[i++] : op - ILOpCode.Ldarg_0];
                    stack.Push(new(x => x[index], z3 == null ? null : $"x{index}"));
                    break;
                case >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4:
                    int value = op switch
                    {
                        ILOpCode.Ldc_i4_s => unchecked((sbyte)il[i++]),
                        ILOpCode.Ldc_i4 => BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i)),
                        _ => (int)op - (int)ILOpCode.Ldc_i4_0
                    };
                    if (op == ILOpCode.Ldc_i4) i += 4;
                    stack.Push(new(_ => Point(value), z3 == null ? null : Z3.Literal(value)));
                    break;
                case ILOpCode.Add or ILOpCode.Sub or ILOpCode.Ceq or ILOpCode.Cgt or ILOpCode.Clt:
                    var right = stack.Pop();
                    var left = stack.Pop();
                    stack.Push(new(x => Binary(op, left.Eval(x), right.Eval(x)),
                        z3 == null ? null : Z3.Binary(op, left.Smt!, right.Smt!)));
                    break;
                case ILOpCode.Ret when stack.Count == 1 && i == il.Length:
                    return stack.Pop();
                default:
                    throw new NotSupportedException($"Unsupported instruction {op} in {method.Name}. Try --finite with explicit domains or --analyze.");
            }
        }
        throw new NotSupportedException($"Missing return in {method.Name}.");
    }

    static Axis Truth(bool always, bool never) => always ? Point(1) : never ? Point(0) : new(0, 1);
    static Axis Binary(ILOpCode op, Axis a, Axis b) => op switch
    {
        ILOpCode.Ceq => Truth(a.Min == a.Max && a == b, a.Max < b.Min || a.Min > b.Max),
        ILOpCode.Cgt => Truth(a.Min > b.Max, a.Max <= b.Min),
        ILOpCode.Clt => Truth(a.Max < b.Min, a.Min >= b.Max),
        ILOpCode.Add => Wrap((long)a.Min + b.Min, (long)a.Max + b.Max),
        ILOpCode.Sub => Wrap((long)a.Min - b.Max, (long)a.Max - b.Min),
        _ => throw new NotSupportedException()
    };

    // A sum or difference of two Int32s can wrap at most once in either
    // direction. If some values wrap and some do not, keep the whole domain.
    static Axis Wrap(long lo, long hi) =>
        (lo < int.MinValue && hi >= int.MinValue) || (lo <= int.MaxValue && hi > int.MaxValue)
            ? All : new(unchecked((int)lo), unchecked((int)hi));

    // Optional SMT-LIB adapter. Only generated variable indices, instructions
    // from the decoder above and fixed-width numeric literals enter the script.
    sealed class Z3(string path, int timeoutMs)
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        string? version;

        internal static string Literal(int value) => $"#x{unchecked((uint)value):x8}";

        internal static string Binary(ILOpCode op, string a, string b)
        {
            string symbol = op switch
            {
                ILOpCode.Add => "bvadd", ILOpCode.Sub => "bvsub",
                ILOpCode.Ceq => "=", ILOpCode.Cgt => "bvsgt", ILOpCode.Clt => "bvslt",
                _ => throw new NotSupportedException()
            };
            string term = $"({symbol} {a} {b})";
            // CLI comparisons push Int32, so even a nested comparison has BV32 operands.
            return op is ILOpCode.Add or ILOpCode.Sub ? term : $"(ite {term} #x00000001 #x00000000)";
        }

        internal int Remaining()
        {
            long left = timeoutMs - clock.ElapsedMilliseconds;
            return left > 0 ? (int)left : throw new TimeoutException($"Z3 search exceeded {timeoutMs} ms.");
        }

        internal int[]? Query(Axis[] box, Rule[] rules)
        {
            var script = new StringBuilder();
            script.AppendLine("(get-info :name)");
            script.AppendLine("(get-info :version)");
            script.AppendLine($"(set-option :timeout {Remaining()})");
            script.AppendLine("(set-logic QF_BV)");
            for (int i = 0; i < box.Length; i++)
            {
                script.AppendLine($"(declare-const x{i} (_ BitVec 32))");
                script.AppendLine($"(assert (bvsle {Literal(box[i].Min)} x{i}))");
                script.AppendLine($"(assert (bvsle x{i} {Literal(box[i].Max)}))");
            }
            foreach (var rule in rules)
                if (rule.Range == null) script.AppendLine($"(assert (= {rule.Smt} #x00000001))");
            script.AppendLine("(check-sat)");

            // Independent processes keep assertions and errors local to one subset.
            // The deadline covers the whole search, including communication and shutdown.
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(path)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    ArgumentList = { "-in", "-smt2" },
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
                }
            };
            if (!process.Start()) throw new InvalidOperationException("Could not start Z3.");
            try
            {
                return Exchange(process, script.ToString(), box)
                    .WaitAsync(TimeSpan.FromMilliseconds(Remaining())).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"Z3 search exceeded {timeoutMs} ms.");
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                    process.WaitForExit(1000);
                }
            }
        }

        async Task<int[]?> Exchange(Process process, string script, Axis[] box)
        {
            // Reject the first byte of stderr, even if the child is blocked
            // filling that pipe before it sends anything on stdout.
            using var stderr = process.StandardError;
            var error = stderr.BaseStream.ReadAsync(new byte[1], 0, 1);
            var exchange = ReadAnswer(process, script, box);
            if (await Task.WhenAny(error, exchange) == error && await error != 0)
                throw new InvalidDataException("Unexpected stderr from Z3.");
            var result = await exchange;
            if (await error != 0) throw new InvalidDataException("Unexpected stderr from Z3.");
            return result;
        }

        async Task<int[]?> ReadAnswer(Process process, string script, Axis[] box)
        {
            using var input = process.StandardInput;
            using var output = process.StandardOutput;
            await input.WriteAsync(script);
            await input.FlushAsync();

            // Bound both the header and the model. At most 64 (xN #xhhhhhhhh)
            // pairs are expected. Reject extra output, including solver errors.
            var buffer = new char[8192];
            int count = 0, lines = 0;
            while (lines < 3)
            {
                int n = await output.ReadAsync(buffer.AsMemory(count));
                if (n == 0) throw new InvalidDataException("Missing or oversized Z3 response.");
                for (int i = count; i < count + n; i++)
                    if (buffer[i] == '\n') lines++;
                count += n;
            }
            string[] header = new string(buffer, 0, count).Replace("\r\n", "\n").Split('\n', 4);
            if (header[0] != "(:name \"Z3\")" || !Regex.IsMatch(header[1], "^\\(:version \"4\\.[0-9]+\\.[0-9]+\"\\)$"))
                throw new InvalidDataException("Expected a Z3 4.x SMT-LIB executable.");
            if (version == null)
            {
                version = header[1];
                Console.WriteLine($"Z3 version: {version.Split('"')[1]}");
            }
            else if (version != header[1]) throw new InvalidDataException("Z3 version changed during search.");
            bool sat = header[2] switch
            {
                "sat" => true,
                "unsat" => false,
                "unknown" => throw new InvalidOperationException("Z3 returned unknown."),
                _ => throw new InvalidDataException("Unexpected Z3 status.")
            };
            if (sat)
            {
                string names = string.Join(" ", Enumerable.Range(0, box.Length).Select(i => $"x{i}"));
                await input.WriteLineAsync($"(get-value ({names}))");
            }
            await input.WriteLineAsync("(exit)");
            await input.FlushAsync();
            input.Close();

            count = await output.ReadBlockAsync(buffer.AsMemory());
            if (count == buffer.Length) throw new InvalidDataException("Excessive output from Z3.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException($"Z3 exited with {process.ExitCode}.");
            string response = (header[3] + new string(buffer, 0, count)).Trim();
            if (!sat && response.Length == 0) return null;

            var model = Regex.Match(response, @"\A\(\s*(?:\(x([0-9]{1,2})\s+#x([0-9a-fA-F]{8})\)\s*)+\)\z");
            if (!sat || !model.Success || model.Groups[1].Captures.Count != box.Length)
                throw new InvalidDataException("Unexpected response from Z3.");
            var row = new int[box.Length];
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = unchecked((int)Convert.ToUInt32(model.Groups[2].Captures[i].Value, 16));
                if (model.Groups[1].Captures[i].Value != i.ToString() || row[i] < box[i].Min || row[i] > box[i].Max)
                    throw new InvalidDataException("Z3 model does not match the search scope.");
            }
            return row;
        }
    }

    // Each visited box either proves failure, gives a concrete example or is
    // partitioned into disjoint exhaustive halves. No budget reset between calls.
    int[]? Find(Rule[] rules)
    {
        var root = scope.ToArray();
        foreach (var rule in rules)
        {
            if (rule.Range is not { } bounds) continue;
            ref Axis a = ref root[rule.Inputs[0]];
            a = new(Math.Max(a.Min, bounds.Min), Math.Min(a.Max, bounds.Max));
        }
        if (z3 != null)
        {
            if (visited == limit) throw new InvalidOperationException($"Search limit reached (Z3 queries: {limit}).");
            visited++;
            var result = z3.Query(root, rules);
            if (result != null) Replay(allRules, rules, null, result);
            return result;
        }
        var pending = new Stack<Axis[]>();
        pending.Push(root);
        while (pending.TryPop(out var box))
        {
            if (visited == limit) throw new InvalidOperationException($"Search limit reached ({limit} boxes).");
            visited++;
            if (box.Any(a => a.Min > a.Max)) continue;
            int split = -1, fewest = int.MaxValue;
            bool rejected = false;
            foreach (var rule in rules)
            {
                Axis result = rule.Test(box);
                if (result.Max == 0) { rejected = true; break; }
                if (result.Min == 1) continue;
                // Prefer a rule with few free inputs, then its widest axis.
                int count = 0, widest = -1;
                long width = 0;
                foreach (int i in rule.Inputs)
                {
                    long span = (long)box[i].Max - box[i].Min;
                    if (span > 0) count++;
                    if (span > width) (widest, width) = (i, span);
                }
                if (count < fewest) (fewest, split) = (count, widest);
            }
            if (rejected) continue;
            foreach (bool high in (ReadOnlySpan<bool>)[false, true])
            {
                var point = box.Select(a => Point(high ? a.Max : a.Min)).ToArray();
                if (rules.All(rule => rule.Test(point) == Point(1))) return point.Select(a => a.Min).ToArray();
            }
            if (split < 0) throw new InvalidOperationException("Inconclusive evaluation.");
            var axis = box[split];
            int mid = axis.Min + (int)(((long)axis.Max - axis.Min) / 2);
            var upper = box.ToArray();
            upper[split] = new(mid + 1, axis.Max);
            box[split] = new(axis.Min, mid);
            pending.Push(upper);
            pending.Push(box);
        }
        return null;
    }

    Rule[] Conflict(Rule[] rules, bool minimum)
    {
        // If deleting a rule admits a witness, that witness still works
        // without the rule after any other deletions. One pass is sufficient.
        var core = rules;
        foreach (var rule in rules)
        {
            var less = core.Where(r => r != rule).ToArray();
            if (Find(less) == null) core = less;
        }
        if (minimum)
            for (int size = 1; size < core.Length; size++)
                foreach (var subset in Subsets(rules, size))
                    if (Find(subset) == null) return subset;
        return core;
    }

    static IEnumerable<Rule[]> Subsets(Rule[] rules, int size)
    {
        var subset = new Rule[size];
        return Next(0, 0);
        IEnumerable<Rule[]> Next(int start, int depth)
        {
            if (depth == size) { yield return subset.ToArray(); yield break; }
            for (int i = start; i <= rules.Length - size + depth; i++)
            {
                subset[depth] = rules[i];
                foreach (var next in Next(i + 1, depth + 1)) yield return next;
            }
        }
    }

    string Show(IEnumerable<Axis> axes) =>
        string.Join(", ", axes.Select((v, i) => $"{factory.Inputs[i].Name}={v}"));

    string Replay(Rule[] all, Rule[] enabled, Rule? removed, int[] row)
    {
        var point = row.Select(Point).ToArray();
        var values = grid?.Values(row) ?? row.Cast<object>().ToArray();
        var errors = factory.Call(values).Errors.ToList();
        foreach (var rule in all)
        {
            bool holds = rule.Check(rule.Inputs.Select(i => values[i]).ToArray());
            if (!holds)
            {
                // Rule order in metadata need not match generator order. Match
                // the multiset of codes with their ordered member names.
                int index = errors.FindIndex(e => e.Code == rule.Code &&
                    e.Members.SequenceEqual(rule.Inputs.Select(i => factory.Inputs[i].Name)));
                if (index < 0) throw new InvalidOperationException($"Missing violation for {rule.Name}.");
                errors.RemoveAt(index);
            }
            if (rule.Test(point) != Point(holds ? 1 : 0) || (!holds && enabled.Contains(rule)) ||
                (holds && removed == rule)) throw new InvalidOperationException($"Replay failed for {rule.Name}.");
        }
        if (errors.Count != 0)
            throw new InvalidOperationException("TryCreate disagrees with the declared rules.");
        return grid?.Show(values) ?? Show(point);
    }

    int Report(bool minimum)
    {
        var rules = allRules = ReadRules().ToArray();
        if (rules.Length is 0 or > 128 || rules.Select(r => r.Name).Distinct().Count() != rules.Length)
            throw new NotSupportedException("Expected 1 to 128 distinct rule names.");
        if (grid == null) Console.WriteLine($"{factory.ModelName} - fixed search scope: {Show(scope)}");
        else Console.WriteLine($"{factory.ModelName} - fixed finite grid: {grid.Description}\nRule rows: {grid.Rows}");
        if (Find(rules) is { } row)
        {
            string example = Replay(rules, rules, null, row);
            z3?.Remaining();
            Console.WriteLine($"Witness: {example}");
            Console.WriteLine(Statistics);
            return 0;
        }
        // Tautologies in the fixed scope cannot occur in any minimal conflict.
        var core = Conflict(rules.Where(r => r.Test(scope) != Point(1)).ToArray(), minimum);
        if (core.Length == 0) throw new InvalidOperationException("Inconsistent empty conflict.");
        var examples = new List<string>();
        foreach (var rule in core)
        {
            var less = core.Where(r => r != rule).ToArray();
            var witness = Find(less) ?? throw new InvalidOperationException("Conflict could not be confirmed.");
            examples.Add($"Without {rule.Name}: {Replay(rules, less, rule, witness)}");
        }
        z3?.Remaining();
        Console.WriteLine(minimum ? "Minimum cardinality in this scope." : "Inclusion-minimal in this scope.");
        Console.WriteLine($"Conflict: {string.Join(", ", core.Select(r => r.Name))}");
        Console.WriteLine("Examples satisfy only the remaining rules of the conflict. Other rules may fail.");
        foreach (string example in examples) Console.WriteLine(example);
        Console.WriteLine(Statistics);
        return 1;
    }
}

// A fixed set of CLR inputs. Numeric ranges are indexed on an exact grid,
// including the scale of a decimal. No float conversion or implicit rounding.
sealed class Domain
{
    readonly Func<int, object> at;
    internal int Count { get; }
    readonly Dictionary<object, string>? labels;
    Domain(int count, Func<int, object> at, Dictionary<object, string>? labels = null) =>
        (Count, this.at, this.labels) = (count, at, labels);
    internal object this[int index] => index >= 0 && index < Count ? at(index) : throw new IndexOutOfRangeException();

    // Preserve the user's spelling when an enum has several names for one value.
    internal string Display(object value) => labels?[value] ?? Format(value);
    static string Format(object value) => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);

    internal static Domain Parse(Type type, string value, int limit)
    {
        bool numeric = type == typeof(int) || type == typeof(long) || type == typeof(decimal);
        if (!numeric && type != typeof(bool) && !type.IsEnum)
            throw new NotSupportedException($"Unsupported finite input type: {type}.");
        if (value.Length is 0 or > 65536 || limit <= 0)
            throw new ArgumentException("Expected 1 to 65536 characters and a positive limit.");

        int separator = value.IndexOf("..", StringComparison.Ordinal);
        if (separator >= 0)
        {
            if (!numeric) throw new ArgumentException("Only numeric inputs allow ranges.");
            var (first, scale) = Number(value[..separator]);
            var (last, otherScale) = Number(value[(separator + 2)..]);
            if (first > last || scale != otherScale)
                throw new ArgumentException("Expected ascending bounds with the same scale.");
            // 96-bit magnitudes leave room for a signed difference even across zero.
            if (last - first >= limit) throw new ArgumentException($"Domain exceeds {limit} values.");
            return new((int)(last - first + 1), index => Box(first + index, scale));
        }

        var tokens = value.Split(',');
        if (tokens.Length > limit) throw new ArgumentException($"Domain exceeds {limit} values.");
        var items = new object[tokens.Length];
        var seen = new Dictionary<object, string>();
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (numeric)
            {
                var (n, scale) = Number(token);
                items[i] = Box(n, scale);
            }
            else if (type == typeof(bool) && token is "true" or "false") items[i] = token == "true";
            else if (type.IsEnum && Enum.IsDefined(type, token)) items[i] = Enum.Parse(type, token);
            else throw new ArgumentException($"Expected an exact {type.Name} literal.");
            // Decimal.Equals would collapse 1.0 and 1.00, distinguishable by CLR code.
            if (!seen.TryAdd(items[i] is decimal ? token : items[i], token))
                throw new ArgumentException("Duplicate value or enum alias in domain.");
        }
        return new(items.Length, index => items[index], numeric ? null : seen);

        (Int128, int) Number(string token)
        {
            int dot = token.IndexOf('.');
            int scale = dot < 0 ? 0 : token.Length - dot - 1;
            if (token.Length > 31 || scale > 28 ||
                !Int128.TryParse(dot < 0 ? token : token.Remove(dot, 1), NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out var n) ||
                Int128.Abs(n) >> 96 != 0 || Format(Box(n, scale)) != token)
                throw new ArgumentException($"Expected a canonical {type.Name} literal with no rounding.");
            return (n, scale);
        }

        object Box(Int128 n, int scale)
        {
            if (type == typeof(int)) return checked((int)n);
            if (type == typeof(long)) return checked((long)n);
            var bits = Int128.Abs(n);
            return new decimal(unchecked((int)bits), unchecked((int)(bits >> 32)),
                unchecked((int)(bits >> 64)), n < 0, (byte)scale);
        }
    }
}
