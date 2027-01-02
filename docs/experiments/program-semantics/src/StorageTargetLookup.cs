using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>One proposed MethodDef in Subject's image. Never a proof of
/// reachability, legal instantiation, binding or coverage. The original
/// ExternalCall and the execution assumptions of Subject still apply.</summary>
public sealed class StorageTargetLookup
{
    public StorageEffectSummary Subject { get; }
    public StorageGap Gap { get; }
    public int? CandidateToken { get; }
    public bool Complete => CandidateToken.HasValue;
    public string? Reason { get; }
    public long Work { get; }

    internal StorageTargetLookup(StorageEffectSummary subject, StorageGap gap,
        AnalysisOptions options, CancellationToken token)
    {
        (Subject, Gap) = (subject, gap);
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            if (gap.Kind != StorageGapKind.ExternalCall)
                throw new Unsupported("Expected an external call gap");
            var candidate = IlModule.StorageDeclaration(subject, gap, budget);
            budget.Charge(0);
            CandidateToken = candidate;
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            Reason = e.Message;
        }
        Work = budget.Work;
    }
}

internal sealed partial class IlModule
{
    internal static int StorageDeclaration(StorageEffectSummary subject, StorageGap gap, AnalysisBudget budget)
    {
        // Membership also checks the image, exact instruction boundary and
        // absence of a constrained prefix. The caller may be a nested body.
        bool found = false;
        foreach (var site in subject.Gaps)
        {
            budget.Charge();
            if (site == gap) { found = true; break; }
        }
        if (!found) throw new Unsupported("Call site is not a gap of this summary");
        using var pe = new PEReader(subject.Image);
        var md = pe.GetMetadataReader();
        var caller = StorageMethod(md, gap.MethodToken);
        var il = pe.GetMethodBody(caller.RelativeVirtualAddress).GetILReader();
        il.Offset = gap.Offset;
        var op = ReadStorageOpcode(ref il);
        if (op is not (ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Newobj) || il.ReadInt32() != gap.Operand)
            throw new Unsupported("Expected an ordinary call or constructor");

        var handle = MetadataTokens.EntityHandle(gap.Operand);
        int arity = 0;
        if (handle.Kind == HandleKind.MethodSpecification)
        {
            budget.Charge();
            var spec = md.GetMethodSpecification((MethodSpecificationHandle)handle);
            var args = md.GetBlobReader(spec.Signature);
            if (args.ReadByte() != 0x0a || (arity = args.ReadCompressedInteger()) <= 0)
                throw new Unsupported("Expected method instantiation");
            handle = spec.Method;
        }
        var definition = handle.Kind switch
        {
            HandleKind.MethodDefinition => (MethodDefinitionHandle)handle,
            HandleKind.MemberReference => LocalDeclaration(md, md.GetMemberReference((MemberReferenceHandle)handle), budget),
            _ => throw new Unsupported("Unsupported method reference")
        };
        var method = md.GetMethodDefinition(definition);
        var signature = md.GetBlobReader(method.Signature);
        int declared = signature.ReadSignatureHeader().IsGeneric ? signature.ReadCompressedInteger() : 0;
        if (declared != arity || method.GetGenericParameters().Count != arity)
            throw new Unsupported("Different method arity");
        if (!ManagedBody(method)) throw new Unsupported("Expected a managed target body");
        if (op == ILOpCode.Callvirt && method.Attributes.HasFlag(MethodAttributes.Virtual))
            throw new Unsupported("Virtual dispatch remains open");
        return MetadataTokens.GetToken(definition);
    }

    private static MethodDefinitionHandle LocalDeclaration(MetadataReader md, MemberReference reference,
        AnalysisBudget budget)
    {
        var parent = reference.Parent;
        int arity = 0;
        if (parent.Kind == HandleKind.TypeSpecification)
        {
            budget.Charge();
            var spec = md.GetTypeSpecification((TypeSpecificationHandle)parent);
            var type = md.GetBlobReader(spec.Signature);
            if (type.ReadByte() != 0x15 || type.ReadByte() is not (0x11 or 0x12))
                throw new Unsupported("Expected a constructed type");
            parent = type.ReadTypeHandle();
            arity = type.ReadCompressedInteger();
            if (arity <= 0) throw new Unsupported("Expected type arguments");
        }
        if (parent.Kind != HandleKind.TypeDefinition)
            throw new Unsupported("Declaring type is not a local definition");
        var owner = md.GetTypeDefinition((TypeDefinitionHandle)parent);
        if (owner.GetGenericParameters().Count != arity)
            throw new Unsupported("Different declaring type arity");

        // Compare the open declaration exactly, without substituting type
        // arguments. Equivalent signatures with different encodings may miss.
        var name = md.GetString(reference.Name);
        var signature = md.GetBlobReader(reference.Signature);
        MethodDefinitionHandle match = default;
        foreach (var handle in owner.GetMethods())
        {
            budget.Charge();
            var method = md.GetMethodDefinition(handle);
            if (!md.StringComparer.Equals(method.Name, name)) continue;
            var candidate = md.GetBlobReader(method.Signature);
            if (candidate.Length != signature.Length) continue;
            budget.Charge(1 + signature.Length / 16);
            if (!SameSignature(signature, candidate)) continue;
            if (!match.IsNil) throw new Unsupported("Ambiguous local declaration");
            match = handle;
        }
        if (match.IsNil) throw new Unsupported("No exact local declaration");
        return match;

        static bool SameSignature(BlobReader a, BlobReader b)
        {
            while (a.RemainingBytes > 0)
                if (a.ReadByte() != b.ReadByte()) return false;
            return true;
        }
    }
}
