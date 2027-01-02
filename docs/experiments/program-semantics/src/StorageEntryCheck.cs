using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Additional premise on a valid, closed, initialized direct entry.</summary>
public enum StorageEntryCondition
{
    /// <summary>No additional input requirement.</summary>
    ValidEntry,
    /// <summary>The original this is a compatible non-null object or a live,
    /// correctly typed managed address with the required read or write permission.</summary>
    ValidThis,
    /// <summary>The indicated array argument is non-null.</summary>
    NonNullArray,
    /// <summary>The indicated argument is a non-null, nonempty zero-based
    /// vector with an element type compatible with the primitive IL operation.</summary>
    NonEmptyVector
}

/// <summary>Every valid entry satisfying Condition first accesses storage at Site.
/// No assertion that such an entry or generic instantiation exists.</summary>
public sealed class StorageRequiredAccess
{
    public StorageSite Site { get; }
    public StorageEntryCondition Condition { get; }
    /// <summary>Zero-based explicit array parameter, excluding this. Null for fields.</summary>
    public int? Parameter { get; }
    /// <summary>Original FieldDef or MemberRef operand in this image. Binding
    /// can depend on the instantiation. Null for arrays.</summary>
    public int? FieldOperand { get; }

    internal StorageRequiredAccess(StorageSite site, StorageEntryCondition condition, int? parameter, int? field) =>
        (Site, Condition, Parameter, FieldOperand) = (site, condition, parameter, field);
}

/// <summary>Universal implication under ExecutionAssumptions, including
/// legal field binding for the actual closed types. Does not establish existence,
/// termination, or the feasibility of any application call.</summary>
public sealed class StorageEntryCheck : ISemanticSummary
{
    /// <summary>Null for a direct session query that never built a whole summary.</summary>
    public StorageEffectSummary? Subject { get; }
    public int DefinitionToken { get; }
    public string Version { get; }
    public StorageCodeModel CodeModel { get; }
    public string Method => StorageEffectSummary.Key(DefinitionToken);
    public string ExecutionAssumptions => StorageEffectSummary.Assumptions(CodeModel) +
        " For each legal closed instantiation under the stated input condition. Existence is not established.";
    public bool RequiresInitializedEnvironment => true;
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public bool Complete => Required != null;
    public StorageRequiredAccess? Required { get; }
    public Verdict UnderCondition => Required == null ? Verdict.Unknown : Verdict.Proved;
    public string? Reason { get; }
    public long Work { get; }

    internal StorageEntryCheck(StorageEffectSummary subject, AnalysisOptions options, CancellationToken token)
        : this(new(null, subject.Reason, subject.Version, subject.CodeModel), subject.DefinitionToken,
            options, token, subject) { }

    internal StorageEntryCheck(StorageQuery query, int id, AnalysisOptions options, CancellationToken token,
        StorageEffectSummary? subject = null)
    {
        Subject = subject;
        DefinitionToken = id;
        CodeModel = query.Model;
        Version = query.Version;
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (query.Error != null) throw new Unsupported(query.Error);
            var result = subject != null ? IlModule.EntryAccess(subject.Image, id, budget) :
                query.Module != null ? query.Module.EntryAccess(id, budget) :
                throw new Unsupported("Expected an implementation IL image without source");
            var dependency = new Dependency(Method, Version, EvidenceKind.IL);
            budget.Charge(0);
            Dependencies = [dependency];
            Required = result;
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
    // One transfer function for both the concrete witness and symbolic origins.
    // Each analysis supplies its own interpretation of arguments and constants.
    private static bool ForwardPrefix<T, TArgs>(ILOpCode op, ref BlobReader il, Stack<T> stack,
        TArgs args, Func<TArgs, int, T> load, T zero, T other)
    {
        switch (op)
        {
            case ILOpCode.Nop: break;
            case ILOpCode.Dup:
                if (!stack.TryPeek(out var top)) throw new Unsupported("Empty stack");
                stack.Push(top); break;
            case ILOpCode.Pop:
                if (!stack.TryPop(out _)) throw new Unsupported("Empty stack");
                break;
            case >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3:
                stack.Push(load(args, (int)op - (int)ILOpCode.Ldarg_0)); break;
            case ILOpCode.Ldarg_s: stack.Push(load(args, il.ReadByte())); break;
            case ILOpCode.Ldarg: stack.Push(load(args, il.ReadUInt16())); break;
            case ILOpCode.Ldc_i4_0: stack.Push(zero); break;
            case ILOpCode.Ldnull:
            case >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4_8:
                stack.Push(other); break;
            case ILOpCode.Ldc_i4_s: stack.Push(il.ReadSByte() == 0 ? zero : other); break;
            case ILOpCode.Ldc_i4: stack.Push(il.ReadInt32() == 0 ? zero : other); break;
            case ILOpCode.Ldc_r4: il.ReadSingle(); stack.Push(other); break;
            case ILOpCode.Ldc_i8 or ILOpCode.Ldc_r8: il.ReadInt64(); stack.Push(other); break;
            default: return false;
        }
        return true;
    }

    private readonly record struct Origin(int? Parameter = null, bool Receiver = false, bool Zero = false);

    internal StorageRequiredAccess EntryAccess(int id, AnalysisBudget budget) => EntryAccess(image, id, budget);

    internal static StorageRequiredAccess EntryAccess(ImmutableArray<byte> bytes, int id, AnalysisBudget budget)
    {
        using var pe = new PEReader(bytes);
        var md = pe.GetMetadataReader();
        CheckImplementation(md, StorageEffectSummary.Key(id));
        var method = StorageMethod(md, id);
        if (!ManagedBody(method)) throw new Unsupported("Expected an ordinary managed IL body");
        if ((method.Attributes & MethodAttributes.RTSpecialName) != 0)
            throw new Unsupported("Runtime special entry");
        bool instance = (method.Attributes & MethodAttributes.Static) == 0;
        var signature = md.GetBlobReader(method.Signature);
        var header = signature.ReadSignatureHeader();
        if ((header.RawValue & ~0x30) != 0 || header.IsInstance != instance)
            throw new Unsupported("Unsupported entry calling convention");
        if (header.IsGeneric) signature.ReadCompressedInteger();
        int count = signature.ReadCompressedInteger();

        // No input construction or allocation proportional to the arity.
        static Origin Load((bool Instance, int Count) entry, int slot)
        {
            if (entry.Instance && slot == 0) return new(Receiver: true);
            int parameter = entry.Instance ? slot - 1 : slot;
            if ((uint)parameter >= entry.Count) throw new Unsupported("Invalid entry argument");
            return new(parameter);
        }
        var stack = new Stack<Origin>();
        Origin Pop() => stack.TryPop(out var value) ? value : throw new Unsupported("Empty stack");
        var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
        while (il.RemainingBytes > 0)
        {
            budget.Charge();
            int pc = il.Offset;
            var op = ReadStorageOpcode(ref il);
            if (ForwardPrefix(op, ref il, stack, (instance, count), Load, new(Zero: true), default)) continue;

            var site = new StorageSite(id, pc, ExplicitAccess(op));
            bool write = site.Access == StorageAccess.Write;
            if (op is ILOpCode.Ldfld or ILOpCode.Ldsfld or ILOpCode.Stfld or ILOpCode.Stsfld)
            {
                bool shared = op is ILOpCode.Ldsfld or ILOpCode.Stsfld;
                if (write) Pop();
                if (!shared && !Pop().Receiver) throw new Unsupported("Expected the entry receiver");
                int operand = il.ReadInt32();
                CheckEntryField(md, operand, shared, write);
                return new(site, shared ? StorageEntryCondition.ValidEntry : StorageEntryCondition.ValidThis,
                    null, operand);
            }
            if (op is ILOpCode.Ldlen or >= ILOpCode.Ldelem_i1 and <= ILOpCode.Ldelem_r8 or
                >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_r8)
            {
                if (write) Pop();
                bool length = op == ILOpCode.Ldlen;
                if (!length && !Pop().Zero) throw new Unsupported("Expected a constant zero index");
                if (Pop().Parameter is not { } parameter) throw new Unsupported("Expected an array argument");
                return new(site, length ? StorageEntryCondition.NonNullArray : StorageEntryCondition.NonEmptyVector,
                    parameter, null);
            }
            // In particular, do not skip transfers or a possible first fault.
            throw new Unsupported($"Unresolved entry at IL_{pc:X4}: {op}");
        }
        throw new Unsupported("No explicit operation in entry prefix");
    }

    private static void CheckEntryField(MetadataReader md, int operand, bool shared, bool write)
    {
        var handle = MetadataTokens.EntityHandle(operand);
        if (!handle.IsNil && handle.Kind == HandleKind.FieldDefinition)
        {
            var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
            if (field.Attributes.HasFlag(FieldAttributes.Static) == shared &&
                !field.Attributes.HasFlag(FieldAttributes.Literal) &&
                !(write && field.Attributes.HasFlag(FieldAttributes.InitOnly))) return;
        }
        if (!handle.IsNil && handle.Kind == HandleKind.MemberReference &&
            md.GetMemberReference((MemberReferenceHandle)handle).GetKind() == MemberReferenceKind.Field)
            return; // Only under the existing assumption of valid, stable binding.
        throw new Unsupported("Expected a legally bound field operand");
    }
}
