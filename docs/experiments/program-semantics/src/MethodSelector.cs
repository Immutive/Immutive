using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;

namespace Immutive.SemanticsAnalysis;

// Select exact static declarations, never convert arguments or infer type arguments.
internal readonly record struct MethodSelector(string Name, bool[]? Parameters, WordKind Kind)
{
    internal static MethodSelector Parse(string member, bool words = false)
    {
        int start = member.IndexOf('(');
        if (start < 0) return new(member, null, default);
        if (start == 0 || !member.EndsWith(')')) throw new Unsupported("Malformed method selector");
        string list = member[(start + 1)..^1];
        string[] args = list.Length == 0 ? [] : list.Split(',');
        bool[] byRef = new bool[args.Length];
        WordKind kind = default;
        for (int i = 0; i < args.Length; i++)
        {
            string item = args[i].Trim();
            if (item.StartsWith("ref ", StringComparison.Ordinal))
            {
                byRef[i] = true;
                item = item[4..];
            }
            var current = item switch
            {
                "int" => WordKind.Int32,
                "uint" when words => WordKind.UInt32,
                "long" when words => WordKind.Int64,
                "ulong" when words => WordKind.UInt64,
                _ => throw new Unsupported("Unsupported integer type in method selector")
            };
            if (i != 0 && kind != current) throw new Unsupported("Mixed integer types");
            kind = current;
        }
        return new(member[..start], byRef, kind);
    }

    internal static string Qualify(string key, IEnumerable<bool> byRef, WordKind kind = WordKind.Int32)
    {
        string type = kind switch
        {
            WordKind.Int32 => "int", WordKind.UInt32 => "uint", WordKind.Int64 => "long",
            WordKind.UInt64 => "ulong", _ => throw new Unsupported("Unknown integer type")
        };
        return key + "(" + string.Join(",", byRef.Select(r => r ? "ref " + type : type)) + ")";
    }

    internal bool Matches(IMethodSymbol method)
    {
        if (Parameters == null) return true;
        if (!method.IsStatic || method.IsGenericMethod || method.Parameters.Length != Parameters.Length) return false;
        var type = Kind switch
        {
            WordKind.UInt32 => SpecialType.System_UInt32, WordKind.Int64 => SpecialType.System_Int64,
            WordKind.UInt64 => SpecialType.System_UInt64, _ => SpecialType.System_Int32
        };
        for (int i = 0; i < Parameters.Length; i++)
            if (method.Parameters[i].Type.SpecialType != type ||
                method.Parameters[i].RefKind != (Parameters[i] ? RefKind.Ref : RefKind.None)) return false;
        return true;
    }

    // The return type of a parameterless method is resolved by the full
    // signature validation. Calls additionally check the caller's word kind.
    internal bool Matches(MetadataReader md, MethodDefinition method, bool predicate = false)
    {
        if (Parameters == null) return true;
        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().RawValue != 0 ||
            signature.ReadCompressedInteger() != Parameters.Length) return false;
        var type = Kind switch
        {
            WordKind.UInt32 => SignatureTypeCode.UInt32, WordKind.Int64 => SignatureTypeCode.Int64,
            WordKind.UInt64 => SignatureTypeCode.UInt64, _ => SignatureTypeCode.Int32
        };
        if (signature.ReadSignatureTypeCode() != (predicate ? SignatureTypeCode.Boolean : type) && Parameters.Length != 0) return false;
        foreach (bool byRef in Parameters)
        {
            if (byRef && signature.ReadSignatureTypeCode() != SignatureTypeCode.ByReference) return false;
            if (signature.ReadSignatureTypeCode() != type) return false;
        }
        return signature.RemainingBytes == 0;
    }
}
