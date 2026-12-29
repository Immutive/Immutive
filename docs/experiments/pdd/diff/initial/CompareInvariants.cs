#:property PublishAot=false
// Run with .NET SDK 10+ on trusted application builds only. This calls both factories.
// The application is shipped as source under tools/, never as a build target or analyzer.
#nullable enable
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

const string usage = """
    dotnet run --file CompareInvariants.cs -- BEFORE.dll AFTER.dll Namespace.Model [--test FILE.cs] [--limit N]
    Executes trusted C# factories. Samples int, bool and their nullable variants.
    Exit 0: no difference observed (not proof); 1: examples found; 2: incomplete or invalid.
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
    string? output = null;
    var seen = new HashSet<string>();
    for (int i = 3; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !seen.Add(args[i])) throw new ArgumentException(usage);
        switch (args[i])
        {
            case "--test": output = args[i + 1]; break;
            case "--limit" when int.TryParse(args[i + 1], out limit) && limit > 0: break;
            default: throw new ArgumentException(usage);
        }
    }

    var before = new Factory(args[0], args[2]);
    var after = new Factory(args[1], args[2]);
    if (!before.Inputs.SequenceEqual(after.Inputs))
        throw new NotSupportedException("Input names, order or types changed. Check positional callers before comparing.");
    var axes = before.Inputs.Select((p,i) => Samples.Values(p.Type, before.Ranges[i], after.Ranges[i])).ToArray();
    var examples = new Dictionary<string, Example>();
    int count = 0, differences = 0;
    bool truncated = false;
    foreach (var input in Samples.Product(axes))
    {
        if (count == limit) { truncated = true; break; }
        var oldResult = before.Call(input);
        var newResult = after.Call(input);
        count++;
        if (oldResult.Description == newResult.Description) continue;
        differences++;
        string kind = oldResult.Accepted ? "Newly rejected" :
            newResult.Accepted ? "Newly accepted" : "Different violations";
        examples.TryAdd(kind,new(input,oldResult,newResult));
    }

    foreach (var (kind, example) in examples)
    {
        if (before.Call(example.Input).Description != example.Before.Description ||
            after.Call(example.Input).Description != example.After.Description)
            throw new InvalidOperationException("Factory results changed on replay. Check determinism.");
        var values = before.Inputs.Select((p,i) => p.Name + " = " + Samples.Literal(example.Input[i]));
        Console.WriteLine($"{kind}: {args[2]}({string.Join(", ", values)})");
        Console.WriteLine($"  before: {example.Before.Description}");
        Console.WriteLine($"  after:  {example.After.Description}");
    }
    Console.WriteLine($"Sampled {count} inputs; {differences} differences; {examples.Count} representative examples. " +
        (truncated ? "Sample limit reached. " : "") + "Sampling does not prove equivalence.");
    if (examples.Count == 0) return truncated ? 2 : 0;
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

sealed record Failure(string Code, string[] Members);
sealed record Observation(bool Accepted, Failure[] Errors)
{
    internal string Description { get; } = Accepted ? "accepted" : "rejected " + JsonSerializer.Serialize(Errors);
}
sealed record Example(object?[] Input, Observation Before, Observation After);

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
    internal (string Name, Type Type)[] Inputs { get; }
    internal (int Min,int Max)?[] Ranges { get; }

    internal Factory(string file, string name)
    {
        var path = Path.GetFullPath(file);
        var type = new Build(path).LoadFromAssemblyPath(path).GetType(name, throwOnError:true)!;
        if (type.FullName != name || type.IsNested || type.IsGenericType ||
            !type.CustomAttributes.Any(a => a.AttributeType.FullName == "Immutive.Invariants.GenerateInvariantFactoryAttribute"
                && a.AttributeType.Assembly.GetName().Name == "Immutive.Invariants"))
            throw new NotSupportedException($"Expected a generated invariant factory on {name}.");
        create = type.GetMethod("TryCreate", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            ?? throw new MissingMethodException(name, "TryCreate");
        var p = create.GetParameters();
        if (p.Length < 3 || create.ReturnType != typeof(bool) || !p[^2].IsOut || !p[^1].IsOut ||
            p[^2].ParameterType != type.MakeByRefType() ||
            p[^1].ParameterType.GetElementType() is not { IsGenericType:true } errors ||
            errors.GetGenericTypeDefinition() != typeof(IReadOnlyList<>) ||
            errors.GenericTypeArguments[0].FullName != "Immutive.Invariants.Violation")
            throw new NotSupportedException("Unsupported TryCreate signature.");
        var violation = errors.GenericTypeArguments[0];
        code = violation.GetProperty("Code")!;
        members = violation.GetProperty("Members")!;
        Inputs = p[..^2].Select(x => (x.Name!,x.ParameterType)).ToArray();
        Ranges = Inputs.Select(x => Range(type.GetProperty(x.Name)!)).ToArray();
    }

    static (int,int)? Range(PropertyInfo property)
    {
        var a = property.CustomAttributes.SingleOrDefault(a =>
            a.AttributeType.FullName == "System.ComponentModel.DataAnnotations.RangeAttribute");
        if (a == null) return null;
        if (a.ConstructorArguments is [{Value:int lo},{Value:int hi}] && lo <= hi) return (lo,hi);
        throw new NotSupportedException($"Unsupported range on {property.Name}.");
    }

    internal Observation Call(object?[] input)
    {
        object?[] args = [..input, null, null];
        bool accepted = (bool)create.Invoke(null,args)!;
        var failures = ((IEnumerable)args[^1]!).Cast<object>().Select(x =>
            new Failure((string)code.GetValue(x)!, ((IEnumerable<string>)members.GetValue(x)!).ToArray())).ToArray();
        if (accepted != (args[^2] != null) || accepted != (failures.Length == 0))
            throw new InvalidOperationException("Inconsistent TryCreate result.");
        return new(accepted, failures);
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

    internal static object?[] Values(Type type, (int Min,int Max)? old, (int Min,int Max)? current)
    {
        var values = new List<object?>();
        if (Nullable.GetUnderlyingType(type) is { } inner) { values.Add(null); type = inner; }
        if (type == typeof(bool)) return [..values, false, true];
        if (type != typeof(int)) throw new NotSupportedException($"Unsupported input type: {type}.");
        values.AddRange([0,1,-1]);
        foreach (var range in new[]{old,current})
        {
            if (range is not { } bounds) continue;
            foreach (var n in new[]{bounds.Min, bounds.Max})
            {
                values.Add(n);
                if (n > int.MinValue) values.Add(n-1);
                if (n < int.MaxValue) values.Add(n+1);
            }
            if ((long)bounds.Max - bounds.Min <= 8)
                for (long i=bounds.Min; i<=bounds.Max; i++) values.Add((int)i);
        }
        values.AddRange([int.MinValue, int.MaxValue]);
        return values.Distinct().ToArray();
    }

    internal static IEnumerable<object?[]> Product(object?[][] axes)
    {
        // Start near equal inputs so a budget cut cannot freeze all the leading axes at zero.
        int diagonal = axes.Min(a => a.Length);
        for (int i=0; i<diagonal; i++) yield return axes.Select(a => a[i]).ToArray();
        var indices = new int[axes.Length];
        while (true)
        {
            if (indices.Any(i => i != indices[0]))
                yield return axes.Select((a,i) => a[indices[i]]).ToArray();
            int k=indices.Length-1;
            while (k >= 0 && ++indices[k] == axes[k].Length) indices[k--]=0;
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
        string type = "global::" + string.Join(".",name.Split('.').Select(Identifier));
        var s = new StringBuilder("""
            // Recorded from the previous build. Review the behavior before adopting it.
            internal static class InvariantRegression
            {
                internal static void Run()
                {
            """).AppendLine();
        foreach (var ex in examples)
        {
            var args = string.Join(", ",ex.Input.Select(Samples.Literal));
            var errors = ex.Before.Errors;
            s.AppendLine("        {")
             .AppendLine($"            var ok = {type}.TryCreate({args}, out var value, out var errors);")
             .AppendLine($"            if (ok != {Samples.Literal(ex.Before.Accepted)} || (value is not null) != ok || errors.Count != {errors.Length}");
            for (int i=0; i<errors.Length; i++)
            {
                var failure = errors[i];
                s.AppendLine($"                || errors[{i}].Code != {JsonSerializer.Serialize(failure.Code)}")
                 .AppendLine($"                || errors[{i}].Members.Count != {failure.Members.Length}");
                for (int j=0; j<failure.Members.Length; j++)
                    s.AppendLine($"                || errors[{i}].Members[{j}] != {JsonSerializer.Serialize(failure.Members[j])}");
            }
            s.AppendLine("               )")
             .AppendLine($"                throw new global::System.InvalidOperationException(\"Invariant changed: {type}({args})\");")
             .AppendLine("        }");
        }
        return s.AppendLine("    }").AppendLine("}").ToString();
    }
}
