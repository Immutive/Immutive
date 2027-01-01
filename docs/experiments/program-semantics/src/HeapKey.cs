using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

// A selector denotes a declaration, never a C# overload resolution request.
// Neither return types nor parameter names select overloads. Recheck return
// types at call sites and the actual MethodDef on intra-module IL calls.
internal static class HeapKey
{
    internal static (string Owner, string Name, string[]? Parameters) Parse(string key)
    {
        int start = key.IndexOf('(');
        string member = start < 0 ? key : key[..start];
        int dot = member.LastIndexOf('.');
        if (dot < 1 || !ValidName(member)) throw new Unsupported("Expected a qualified method name");
        string[]? parameters = null;
        if (start >= 0)
        {
            if (!key.EndsWith(')')) throw new Unsupported("Unclosed heap method signature");
            var list = key[(start + 1)..^1];
            parameters = list.Length == 0 ? [] : list.Split(',', StringSplitOptions.TrimEntries);
            foreach (var parameter in parameters)
                if (parameter is "void" || parameter is not ("ref int" or "int[]") && !ValidName(parameter))
                    throw new Unsupported("Expected int, ref int, int[] or a qualified class name");
        }
        return (member[..dot], member[(dot + 1)..], parameters);
    }

    private static bool ValidName(string name) => name.Split('.').All(SyntaxFacts.IsValidIdentifier);

    internal static string Format(string name, string[] parameters) =>
        name + "(" + string.Join(",", parameters) + ")";
}

/// <summary>A unique method in one implementation image. This is structural
/// evidence only. No assertion about its behavior or executability follows.</summary>
public sealed class HeapMethodBinding
{
    public string Method { get; }
    public string? AssemblyIdentity { get; }
    public string? Version { get; }
    public int? DefinitionToken { get; }
    public string? Reason { get; }
    public bool Complete => DefinitionToken.HasValue;

    internal HeapMethodBinding(string method, IlModule? module, int? definition, string? reason) =>
        (Method, AssemblyIdentity, Version, DefinitionToken, Reason) =
            (method, module?.Identity, module?.Version, definition, reason);
}

public sealed partial class AnalysisSession
{
    /// <summary>Resolve a selector against the implementation image without
    /// lowering the body. A token is meaningful only within that image.</summary>
    public HeapMethodBinding BindHeapMethod(string method, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(method);
        var budget = new AnalysisBudget(options, cancellationToken);
        try
        {
            budget.Charge();
            if (module == null) throw new Unsupported(moduleError ?? "Expected an implementation image");
            int id = module.SelectHeapToken(method, cancellationToken, budget.Charge) ??
                throw new Unsupported($"No matching method: {method}");
            budget.Charge(0);
            return new(method, module, id, null);
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(method, module, null, e.Message);
        }
    }
}
