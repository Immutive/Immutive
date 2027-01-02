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
    internal static void Report(byte[] math, string sdk, bool specs)
    {
        Console.WriteLine(specs ?
            "image\troot\tcaller\toffset\toperand\topcode\ttarget\tarity\tentry-work\ttarget-work\tjoin-work\topen\tstatus" :
            "image\troot\tcaller\toffset\tkind\toperand\tfamily\tform\topcode");
        int questions = Image(math, "MathNet.Numerics", "cfa23b035149aeab742f89202e316955cc770d6387a5f0f872335dc8f310522a", specs);
        foreach (var (path, hash) in StorageDemandScope.Inputs)
            questions += Image(File.ReadAllBytes(Path.Combine(sdk, path)), Path.GetFileNameWithoutExtension(path), hash, specs);
        if (questions != 22183) throw new InvalidDataException("Review write question selection");
    }

    private static int Image(byte[] bytes, string name, string digest, bool specs)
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
                if (specs)
                {
                    if (result.Gaps.Length == 1 && family == "L" && form == "MethodSpec.MethodDef")
                        Inspect(md, name, session, result, gap, op);
                    continue;
                }
                Console.WriteLine($"{name}\t{id:X8}\t{gap.MethodToken:X8}\t{gap.Offset}\t{gap.Kind}\t{gap.Operand:X8}\t{family}\t{form}\t{op}");
            }
        }
        Console.Error.WriteLine($"{name}\t{count}");
        return count;
    }

    // Follow one declaration as a hypothesis. Charge both queries and the
    // composition, including repeated work. Do not alter the original summary.
    private static void Inspect(MetadataReader md, string name, AnalysisSession session,
        StorageEffectSummary entry, StorageGap gap, ILOpCode op)
    {
        var spec = md.GetMethodSpecification((MethodSpecificationHandle)MetadataTokens.EntityHandle(gap.Operand));
        var method = md.GetMethodDefinition((MethodDefinitionHandle)spec.Method);
        int targetId = MetadataTokens.GetToken(spec.Method);
        var args = md.GetBlobReader(spec.Signature);
        int arity = method.GetGenericParameters().Count;
        if (op is not (ILOpCode.Call or ILOpCode.Callvirt) ||
            op == ILOpCode.Callvirt && (method.Attributes & (MethodAttributes.Virtual | MethodAttributes.Static)) != 0 ||
            arity == 0 || args.ReadSignatureHeader().Kind != SignatureKind.MethodSpecification ||
            args.ReadCompressedInteger() != arity)
            throw new InvalidDataException("Unexpected transfer or arity");
        int left = 2000 - checked((int)entry.Work);
        var target = session.AnalyzeStorageEffects(targetId, new(left));
        long join = 0;
        int? open = null;
        string status;
        if (!target.Complete) status = target.Reason == "Work limit" ? "target-budget" : "unsupported";
        else
        {
            var test = entry.ComposeTargets(
                new Dictionary<StorageGap, System.Collections.Immutable.ImmutableArray<StorageEffectSummary>>
                    { [gap] = [target] }, new(left - checked((int)target.Work)));
            join = test.Work;
            if (test.NoWrite != Unknown || entry.NoWrite != Unknown)
                throw new InvalidDataException("Lost coverage requirement");
            if (!test.Complete)
            {
                if (test.Reason != "Work limit" || test.NoWriteWhenCovered != Unknown)
                    throw new InvalidDataException("Unexpected composition failure");
                status = "join-budget";
            }
            else
            {
                var other = target.Gaps.Where(g => g != gap).ToHashSet();
                bool writes = target.PossibleSites.Any(s => s.Access.HasFlag(StorageAccess.Write));
                if (target.Work + join > left || test.RequiredTargets.Count != 1 ||
                    test.RequiredTargets[gap].Single() != target || !other.SetEquals(test.RemainingGaps) ||
                    test.NoWriteWhenCovered != (!writes && other.Count == 0 ? Proved : Unknown) ||
                    test.NoWriteAssumingNoRemainingWrites != (!writes ? Proved : Unknown))
                    throw new InvalidDataException("Unexpected conditional result");
                open = test.RemainingGaps.Length;
                status = writes ? "candidate" : open > 0 ? "gap" : "covered";
            }
        }
        Console.WriteLine($"{name}\t{entry.DefinitionToken:X8}\t{gap.MethodToken:X8}\t{gap.Offset}\t{gap.Operand:X8}\t{op}" +
            $"\t{targetId:X8}\t{arity}\t{entry.Work}\t{target.Work}\t{join}\t{open}\t{status}");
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
