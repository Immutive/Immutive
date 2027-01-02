using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;

namespace Immutive.SemanticsAnalysis;

/// <summary>One instruction in the witness image. Offsets are local to MethodToken.</summary>
public readonly record struct StorageInstruction(int MethodToken, int Offset);

/// <summary>A direct-entry witness, including each call and any intervening returns.
/// Receiver, Arguments and ArrayParameter refer to the entry, even for an access
/// inside a callee. Site need not be in a partially expanded subject.</summary>
public sealed class StorageTraceWitness
{
    public StorageCodeModel CodeModel { get; }
    public string Version { get; }
    public StorageSite Site { get; }
    public ImmutableArray<StorageInstruction> Path { get; }
    public StorageReceiver? Receiver { get; }
    public int? ReceiverType => Receiver?.TypeToken;
    public ImmutableArray<StorageInput> Arguments { get; }
    public int? FieldToken { get; }
    public int? ArrayParameter { get; }
    public int? ElementIndex { get; }

    internal StorageTraceWitness(StorageEffectSummary subject, StoragePrefix<StorageInstruction> hit)
    {
        CodeModel = subject.CodeModel;
        Version = subject.Version;
        Path = hit.Path;
        Site = new(Path[^1].MethodToken, Path[^1].Offset, hit.Access);
        Receiver = hit.Receiver;
        Arguments = hit.Arguments;
        FieldToken = hit.Field;
        ArrayParameter = hit.Array;
        ElementIndex = hit.Index;
    }
}

/// <summary>Whole-execution absence under Subject.ExecutionAssumptions.
/// Only a successful operation refutes it. Failure to find a witness keeps
/// the original answers, including any proofs.</summary>
public sealed class StorageTraceCheck
{
    public StorageEffectSummary Subject { get; }
    public StorageTraceWitness? Witness { get; }
    public Verdict NoRead => Witness?.Site.Access == StorageAccess.Read ? Verdict.Refuted : Subject.NoRead;
    public Verdict NoWrite => Witness?.Site.Access == StorageAccess.Write ? Verdict.Refuted : Subject.NoWrite;
    public string? Reason { get; }
    /// <summary>Last instruction examined on a failed search. Null for success
    /// or if the search stopped before visiting an instruction.</summary>
    public StorageInstruction? StoppedAt { get; }
    public long Work { get; }

    internal StorageTraceCheck(StorageEffectSummary subject, AnalysisOptions options, CancellationToken token,
        StorageReceiverIndex? receivers = null)
    {
        Subject = subject;
        var result = IlModule.FindAccess(subject, options, token, follow: true,
            static (id, pc) => new StorageInstruction(id, pc), receivers);
        Work = result.Work;
        Reason = result.Reason;
        StoppedAt = result.StoppedAt;
        if (result.Hit is { } hit) Witness = new(subject, hit);
    }
}

internal readonly record struct StoragePrefix<T>(StorageAccess Access, ImmutableArray<T> Path,
    StorageReceiver? Receiver, ImmutableArray<StorageInput> Arguments, int? Field, int? Array, int? Index);

internal sealed partial class IlModule
{
    internal static (StoragePrefix<T>? Hit, long Work, string? Reason, StorageInstruction? StoppedAt) FindAccess<T>(
        StorageEffectSummary subject, AnalysisOptions options, CancellationToken token,
        bool follow, Func<int, int, T> position, StorageReceiverIndex? receivers = null)
    {
        var budget = new AnalysisBudget(options, token);
        StorageInstruction? stopped = null;
        try
        {
            budget.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            if (!follow && subject.NoReadInBody == Verdict.Proved && subject.NoWriteInBody == Verdict.Proved)
                throw new Unsupported("No explicit access in this activation");
            if (follow && subject.NoRead == Verdict.Proved && subject.NoWrite == Verdict.Proved)
                throw new Unsupported("No explicit access in this execution");
            var hit = FirstAccess(subject, budget, follow, position, ref stopped, receivers);
            budget.Charge(0);
            return (hit, budget.Work, null, null);
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return (null, budget.Work, e.Message, stopped);
        }
    }

    private readonly record struct PrefixFrame(int Id, BlobReader Continuation,
        IReadOnlyList<PrefixValue> Arguments, Stack<PrefixValue> Stack, bool ExpectsValue);

    // Same declaring type, ordinary MethodDef, no constructors, generic context,
    // implicit receiver adaptation or virtual lookup. The entry's binding and
    // initialization assumptions extend to every callee on the path.
    private static (int Rva, PrefixValue[] Arguments, bool ReturnsValue) BindPrefix(
        MetadataReader md, TypeDefinitionHandle owner, ILOpCode op, int id,
        Stack<PrefixValue> stack, AnalysisBudget budget)
    {
        budget.Charge();
        if (Transfer(md, op, id, constrained: false) is { } gap)
            throw new Unsupported($"Unresolved call in access prefix: {gap}");
        var method = StorageMethod(md, id);
        if (method.GetDeclaringType() != owner || method.GetGenericParameters().Count != 0 ||
            (method.Attributes & MethodAttributes.RTSpecialName) != 0)
            throw new Unsupported("Unsupported call in access prefix");

        bool instance = (method.Attributes & MethodAttributes.Static) == 0;
        var signature = md.GetBlobReader(method.Signature);
        budget.Charge(signature.Length);
        if (signature.ReadSignatureHeader().RawValue != (instance ? 0x20 : 0) ||
            !instance && op == ILOpCode.Callvirt)
            throw new Unsupported("Unsupported callee calling convention");
        int count = signature.ReadCompressedInteger();
        int slots = count + (instance ? 1 : 0);
        if (slots > stack.Count) throw new Unsupported("Missing call arguments");
        var probe = signature;
        bool returns = probe.ReadByte() != (byte)SignatureTypeCode.Void;
        if (returns) ReadClosedType(md, ref signature, budget);
        else signature = probe;
        for (int i = 0; i < count; i++) ReadClosedType(md, ref signature, budget);
        if (signature.RemainingBytes != 0) throw new Unsupported("Trailing callee signature data");

        // Do not synthesize a new receiver, vector or zero index at a call.
        budget.Charge(slots);
        var args = new PrefixValue[slots];
        for (int i = slots - 1; i >= 0; i--)
        {
            if ((i & 255) == 0) budget.Charge(0);
            args[i] = stack.Pop();
        }
        if (instance && args[0] != PrefixValue.This)
            throw new Unsupported("Unconfirmed receiver in access prefix");
        return (method.RelativeVirtualAddress, args, returns);
    }
}
