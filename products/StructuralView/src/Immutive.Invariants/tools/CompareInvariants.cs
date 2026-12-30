#:property PublishAot=false
// Run with .NET SDK 10+ on trusted application builds only. This calls both factories.
// The application is shipped as source under tools/, never as a build target or analyzer.
#nullable enable
using System.Buffers.Binary;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

const string usage = """
    dotnet run --file CompareInvariants.cs -- BEFORE.dll AFTER.dll Namespace.Model [--test FILE.cs] [--limit N] [--inputs DIR] [--explore]
    Executes trusted C# factories. Samples int, bool and their nullable variants.
    Exit 0: no difference observed (not proof); 1: examples found; 2: incomplete or invalid.
    --inputs replays captured test calls first. --explore also varies integers around test inputs or defaults.
    --test creates a new C# file that asserts the previous behavior. Review before adopting.
    """;
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return 0;
}

try
{
    if (args.Length < 3) throw new ArgumentException(usage);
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
    if (SameContents(args[0], args[1]))
        Console.WriteLine("The two application DLLs have identical bytes. If you expected a change, rebuild and check both paths. Dependencies may differ.");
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
    Console.Error.WriteLine($"Comparison incomplete: {ex.GetBaseException().Message}");
    return 2;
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
    readonly PropertyInfo code, members;
    internal string? AssemblyName => create.DeclaringType!.Assembly.GetName().Name;
    internal string? ModelName => create.DeclaringType!.FullName;
    internal (string Name, Type Type)[] Inputs { get; }
    internal (int Min, int Max)?[] Ranges { get; }

    internal ILookup<string, int> Hints { get; }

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
        Hints = (from method in type.GetMethods(BindingFlags.Static | BindingFlags.Public |
                                              BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                 from attr in method.CustomAttributes
                 where attr.AttributeType.FullName == "Immutive.Invariants.InvariantAttribute"
                 from value in RuleConstants.Read(method).Distinct().Take(16)
                 from member in (IList<CustomAttributeTypedArgument>)attr.ConstructorArguments[0].Value!
                 select (Name: (string)member.Value!, value)).ToLookup(x => x.Name, x => x.value);
    }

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
