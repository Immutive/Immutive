using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// This is a description of what a package actually reported. Signature
// features describe the original source, independently of analyzer version.
internal sealed class ProductCensus(string path)
{
    private sealed record Row(string Project, string File, int Line, int Column, string Method, string Result,
        string Diagnostic, string? Reason, string? SignatureDetail, string[] Features, string? Message, string[]? Blockers);

    private readonly List<Row> rows = [];

    private readonly Dictionary<string, string> sources = new();

    public void RecordSources(string project, SyntaxTree[] files)
    {
        foreach (var tree in files)
        {
            var content = Encoding.UTF8.GetBytes(tree.GetText().ToString());
            sources.Add(project + "/" + tree.FilePath, Convert.ToHexString(SHA256.HashData(content)));
        }
    }

    public void Add(string project, MethodDeclarationSyntax declaration, IMethodSymbol method, Diagnostic? diagnostic)
    {
        var position = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
        var message = diagnostic?.GetMessage(CultureInfo.InvariantCulture);
        var (reason, detail) = diagnostic?.Id == "PURE003" ? Classify(message!) : (null, null);
        string[]? blockers = diagnostic?.Properties.TryGetValue("Immutive.Purity.Blockers", out var codes) == true
            ? codes?.Split(';', StringSplitOptions.RemoveEmptyEntries) : null;
        rows.Add(new(project, declaration.SyntaxTree.FilePath, position.Line + 1, position.Character + 1,
            method.ToDisplayString(), method.ReturnType.ToDisplayString(), diagnostic?.Id ?? "clean",
            reason, detail, Features(method).ToArray(), message, blockers));
    }

    // beta.3 exposes the explanation in the invariant message, not a structured
    // property. Keep new detail in Message without changing the comparison group.
    private static (string Reason, string? Detail) Classify(string message)
    {
        var index = message.IndexOf(" (", StringComparison.Ordinal);
        if (!message.StartsWith("Cannot verify ", StringComparison.Ordinal) || index < 0 || !message.EndsWith(')'))
            throw new InvalidOperationException($"Review unexpected PURE003 message: {message}");
        var reason = message[(index + 2)..^1];
        const string signature = "unsupported signature or dispatch";
        if (reason == signature) return (signature, "unspecified");
        if (!reason.StartsWith(signature + ": ", StringComparison.Ordinal)) return (reason, null);
        var detail = reason[(signature.Length + 2)..];
        if (detail.StartsWith("parameter '", StringComparison.Ordinal)) detail = "parameter";
        if (detail.StartsWith("by-reference parameter '", StringComparison.Ordinal)) detail = "by-reference parameter";
        return (signature, detail);
    }

    private static IEnumerable<string> Features(IMethodSymbol method)
    {
        if (method.IsVirtual || method.IsAbstract) yield return "virtual";
        if (method.IsAsync) yield return "async";
        if (method.RefKind != RefKind.None || method.Parameters.Any(p => p.RefKind != RefKind.None)) yield return "by-reference";
        if (method.IsGenericMethod) yield return "generic-method";
        if (method.ContainingType.IsGenericType) yield return "generic-owner";
        if (!method.IsStatic) yield return "instance";
        if (method.Parameters.Any(p => !Scalar(p.Type))) yield return "non-scalar-input";
        if (method.ReturnsVoid) yield return "void";
        else if (!Scalar(method.ReturnType)) yield return "non-scalar-result";
    }

    internal static bool Scalar(ITypeSymbol t) => t.TypeKind == TypeKind.Enum ||
        t.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or
            SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Decimal or SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_DateTime;

    public void Write(Assembly analyzer)
    {
        if (rows.Select(r => r.Project).Distinct().Count() != 4 ||
            rows.DistinctBy(r => (r.Project, r.File, r.Line, r.Column)).Count() != rows.Count)
            throw new InvalidOperationException("Incomplete product census or duplicate method.");
        var unknown = rows.Where(r => r.Reason != null).ToArray();
        var signatures = unknown.Where(r => r.SignatureDetail != null).ToArray();
        var result = new
        {
            Analyzer = analyzer.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            Roslyn = typeof(Compilation).Assembly.GetName().Version?.ToString(),
            Runtime = Environment.Version.ToString(),
            SourceTextSha256 = sources,
            Total = rows.Count,
            Unknown = unknown.Length,
            Reasons = unknown.CountBy(r => r.Reason!).ToDictionary(),
            SignatureDetails = signatures.CountBy(r => r.SignatureDetail!).ToDictionary(),
            SignatureShapes = signatures.CountBy(r => r.Features.FirstOrDefault() ?? "other").ToDictionary(),
            MultipleBlockers = unknown.Count(r => r.Blockers is { Length: > 1 }),
            DeclarationBlockers = unknown.SelectMany(r => r.Blockers ?? [])
                .CountBy(code => code.Split(':')[0]).ToDictionary(),
            Methods = rows
        };
        using var file = File.Open(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, result, new JsonSerializerOptions { WriteIndented = true });
    }
}
