using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

// The opt-in model assumes the .NET 10 contract at runtime. A familiar spelling alone
// does not identify a framework member. Accept the core library and its reference facade.
internal static class ClampContract
{
    internal static readonly Dependency Evidence =
        new("System.Math.Clamp(Int32,Int32,Int32)", ".NET 10 / min <= max / v1", EvidenceKind.TrustedContract);

    internal static bool Matches(IMethodSymbol method, CSharpCompilation compilation) =>
        method.Name == "Clamp" && method.ContainingType.MetadataName == "Math" &&
        method.ContainingNamespace.ToDisplayString() == "System" &&
        method.Parameters is [{ RefKind: RefKind.None }, { RefKind: RefKind.None }, { RefKind: RefKind.None }] &&
        SymbolEqualityComparer.Default.Equals(method.ContainingAssembly,
            compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly) &&
        Platform(method.ContainingAssembly.Name, method.ContainingAssembly.Identity.PublicKeyToken.AsSpan());

    internal static bool Matches(MetadataReader md, MemberReferenceHandle handle)
    {
        var method = md.GetMemberReference(handle);
        if (!md.StringComparer.Equals(method.Name, "Clamp") || method.Parent.Kind != HandleKind.TypeReference ||
            !md.GetBlobBytes(method.Signature).AsSpan().SequenceEqual(new byte[] { 0, 3, 8, 8, 8, 8 }))
            return false;
        var type = md.GetTypeReference((TypeReferenceHandle)method.Parent);
        if (type.ResolutionScope.Kind != HandleKind.AssemblyReference ||
            !md.StringComparer.Equals(type.Name, "Math") || !md.StringComparer.Equals(type.Namespace, "System"))
            return false;
        var assembly = md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope);
        return Platform(md.GetString(assembly.Name), md.GetBlobBytes(assembly.PublicKeyOrToken));
    }

    private static bool Platform(string name, ReadOnlySpan<byte> token) => (name, Convert.ToHexStringLower(token)) is
        ("System.Private.CoreLib", "7cec85d7bea7798e") or ("System.Runtime", "b03f5f7f11d50a3a");
}
