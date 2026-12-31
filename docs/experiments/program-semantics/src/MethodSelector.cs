using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;

namespace Immutive.SemanticsAnalysis;

// A selector denotes an exact static declaration. Never perform numeric conversions,
// infer generic arguments or guess which of several declarations is meant.
internal readonly record struct MethodSelector(string Name, bool[]? Parameters)
{
    internal static MethodSelector Parse(string member)
    {
        int start = member.IndexOf('(');
        if (start < 0) return new(member, null);
        if (start == 0 || !member.EndsWith(')')) throw new Unsupported("Malformed method selector");
        string list = member[(start + 1)..^1];
        bool[] parameters = list.Length == 0 ? [] : list.Split(',').Select(s => s.Trim() switch
        {
            "int" => false,
            "ref int" => true,
            _ => throw new Unsupported("Expected int or ref int in method selector")
        }).ToArray();
        return new(member[..start], parameters);
    }

    internal static string Qualify(string key, IEnumerable<bool> byRef) =>
        key + "(" + string.Join(",", byRef.Select(r => r ? "ref int" : "int")) + ")";

    internal bool Matches(IMethodSymbol method)
    {
        if (Parameters == null) return true;
        if (!method.IsStatic || method.IsGenericMethod || method.Parameters.Length != Parameters.Length) return false;
        for (int i = 0; i < Parameters.Length; i++)
            if (method.Parameters[i].Type.SpecialType != SpecialType.System_Int32 ||
                method.Parameters[i].RefKind != (Parameters[i] ? RefKind.Ref : RefKind.None)) return false;
        return true;
    }

    // Prefilter only. The full IL validation (attributes, ref kind, modifiers, body,
    // accessibility, etc.) still runs on the unique matched method before reuse.
    internal bool Matches(MetadataReader md, MethodDefinition method)
    {
        if (Parameters == null) return true;
        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().RawValue != 0 || signature.ReadCompressedInteger() != Parameters.Length ||
            signature.ReadSignatureTypeCode() != SignatureTypeCode.Int32) return false;
        foreach (bool byRef in Parameters)
        {
            if (byRef && signature.ReadSignatureTypeCode() != SignatureTypeCode.ByReference) return false;
            if (signature.ReadSignatureTypeCode() != SignatureTypeCode.Int32) return false;
        }
        return signature.RemainingBytes == 0;
    }
}
