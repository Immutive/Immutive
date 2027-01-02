using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

// Research control only. Classify where to look for evidence. None of these
// classes resolves a slot, binds a signature or implies absence of a write.
internal static class StorageObligations
{
    internal static void Report(byte[] math, string sdk)
    {
        Console.WriteLine("image\troot\tcaller\toffset\tkind\toperand\tfamily\tform\topcode");
        int questions = Image(math, "MathNet.Numerics", "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a");
        foreach (var (path, hash) in StorageDemandScope.Inputs)
            questions += Image(File.ReadAllBytes(Path.Combine(sdk, path)), Path.GetFileNameWithoutExtension(path), hash);
        if (questions != 22183) throw new InvalidDataException("Review write question selection");
    }

    private static int Image(byte[] bytes, string name, string digest)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest) throw new InvalidDataException(name);
        var session = new AnalysisSession(implementation: bytes);
        using var pe = new PEReader(new MemoryStream(bytes, writable: false));
        var md = pe.GetMetadataReader();
        int count = 0;
        foreach (var h in md.MethodDefinitions)
        {
            var m = md.GetMethodDefinition(h);
            if (m.RelativeVirtualAddress == 0 || m.Attributes.HasFlag(MethodAttributes.SpecialName)) continue;
            int id = MetadataTokens.GetToken(h);
            var result = session.AnalyzeStorageEffects(id, new(2000));
            if (!result.Complete || result.NoWrite != Unknown || result.NoWriteAssumingNoGapWrites != Proved) continue;
            if (result.Gaps.IsEmpty || result.Gaps.Distinct().Count() != result.Gaps.Length ||
                result.PossibleSites.Any(s => s.Access.HasFlag(StorageAccess.Write)))
                throw new InvalidDataException("Expected only unanswered transfers");
            count++;
            foreach (var gap in result.Gaps)
            {
                var caller = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(gap.MethodToken));
                var il = pe.GetMethodBody(caller.RelativeVirtualAddress).GetILReader();
                il.Offset = gap.Offset;
                var op = (ILOpCode)il.ReadByte();
                if (op is not (ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Calli or ILOpCode.Newobj or ILOpCode.Jmp)
                    || il.ReadInt32() != gap.Operand || gap.Kind == StorageGapKind.UnexpandedCall)
                    throw new InvalidDataException("Unmatched position");
                var (family, form) = Classify(md, gap, op);
                Console.WriteLine($"{name}\t{id:X8}\t{gap.MethodToken:X8}\t{gap.Offset}\t{gap.Kind}\t{gap.Operand:X8}\t{family}\t{form}\t{op}");
            }
        }
        Console.Error.WriteLine($"{name}\t{count}");
        return count;
    }

    private static (string Family, string Form) Classify(MetadataReader md, StorageGap gap, ILOpCode op)
    {
        if (gap.Kind == StorageGapKind.VirtualCall) return ("V", "MethodDef");
        if (gap.Kind != StorageGapKind.ExternalCall) return ("O", gap.Kind.ToString());
        EntityHandle target = MetadataTokens.EntityHandle(gap.Operand);
        bool spec = target.Kind == HandleKind.MethodSpecification;
        if (spec) target = md.GetMethodSpecification((MethodSpecificationHandle)target).Method;
        if (target.Kind == HandleKind.MethodDefinition)
        {
            var declaration = md.GetMethodDefinition((MethodDefinitionHandle)target);
            bool virt = op == ILOpCode.Callvirt && declaration.Attributes.HasFlag(MethodAttributes.Virtual);
            return (virt ? "V" : "L", "MethodSpec.MethodDef");
        }
        if (target.Kind != HandleKind.MemberReference) return ("O", target.Kind.ToString());
        var owner = md.GetMemberReference((MemberReferenceHandle)target).Parent;
        string form = spec ? "MethodSpec.MemberRef." : "MemberRef.";
        if (owner.Kind == HandleKind.TypeSpecification)
        {
            // Inspect only the generic head, not the type arguments or their
            // effects. Arrays and unrecognized owners stay in the other set.
            form += "TypeSpec.";
            var blob = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)owner).Signature);
            if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance ||
                blob.ReadSignatureTypeCode() != SignatureTypeCode.TypeHandle) return ("O", form + "Other");
            owner = blob.ReadTypeHandle();
        }
        if (owner.Kind == HandleKind.TypeDefinition) return ("L", form + "TypeDef");
        if (owner.Kind != HandleKind.TypeReference) return ("O", form + owner.Kind);
        var scope = md.GetTypeReference((TypeReferenceHandle)owner).ResolutionScope;
        while (scope.Kind == HandleKind.TypeReference)
            scope = md.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
        return scope.Kind == HandleKind.AssemblyReference ? ("X", form + "AssemblyRef") : ("O", form + scope.Kind);
    }
}
