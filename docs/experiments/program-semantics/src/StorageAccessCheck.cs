using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Argument values for a concrete direct-entry prefix. The array is a
/// fresh zero-initialized vector of the exact declared primitive element type.</summary>
public enum StorageInput { Zero, Null, SingleElementArray }

/// <summary>A successful operation in the subject's own activation. Replay the
/// offsets in order on the identified image. The receiver, when present, is a
/// non-null object of the exact TypeDef. Initial field contents are irrelevant.
/// This does not establish reachability from application code.</summary>
public sealed class StorageAccessWitness
{
    public string Version { get; }
    public StorageSite Site { get; }
    public ImmutableArray<int> InstructionOffsets { get; }
    public int? ReceiverType { get; }
    public ImmutableArray<StorageInput> Arguments { get; }
    public int? FieldToken { get; }
    /// <summary>Zero-based explicit argument number, excluding this.</summary>
    public int? ArrayParameter { get; }
    /// <summary>Null for an array length or a field.</summary>
    public int? ElementIndex { get; }

    internal StorageAccessWitness(StorageEffectSummary subject, StorageAccess access, ImmutableArray<int> path,
        int? receiver, ImmutableArray<StorageInput> arguments, int? field, int? array, int? index)
    {
        Version = subject.Version;
        Site = new(subject.DefinitionToken, path[^1], access);
        InstructionOffsets = path;
        ReceiverType = receiver;
        Arguments = arguments;
        FieldToken = field;
        ArrayParameter = array;
        ElementIndex = index;
    }
}

/// <summary>The two whole-execution properties under Subject.ExecutionAssumptions.
/// A proof comes from Subject. A refutation always has an explicit witness.
/// A failed search leaves both original answers intact.</summary>
public sealed class StorageAccessCheck
{
    public StorageEffectSummary Subject { get; }
    public StorageAccessWitness? Witness { get; }
    public Verdict NoRead => Witness?.Site.Access == StorageAccess.Read ? Verdict.Refuted : Subject.NoRead;
    public Verdict NoWrite => Witness?.Site.Access == StorageAccess.Write ? Verdict.Refuted : Subject.NoWrite;
    /// <summary>Reason the search returned no witness, even when absence was already proved.</summary>
    public string? Reason { get; }
    /// <summary>Additional work only. The subject's work is accounted for separately.</summary>
    public long Work { get; }

    internal StorageAccessCheck(StorageEffectSummary subject, AnalysisOptions options, CancellationToken token)
    {
        Subject = subject;
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            if (subject.NoReadInBody == Verdict.Proved && subject.NoWriteInBody == Verdict.Proved)
                throw new Unsupported("No explicit access in this activation");
            var example = IlModule.FirstAccess(subject, budget);
            budget.Charge(0);
            Witness = example;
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
    // These are properties of a single chosen execution, not may-values.
    // Only the original this and a particular non-null vector authorize an
    // indirect operation. Other scalar values may be copied but never indexed.
    private enum PrefixValue { Other, This, Zero, Vector }

    internal static StorageAccessWitness FirstAccess(StorageEffectSummary subject, AnalysisBudget budget)
    {
        using var pe = new PEReader(subject.Image);
        var md = pe.GetMetadataReader();
        var method = StorageMethod(md, subject.DefinitionToken);
        var owner = method.GetDeclaringType();
        var type = md.GetTypeDefinition(owner);
        bool instance = !method.Attributes.HasFlag(MethodAttributes.Static);
        if (method.Attributes.HasFlag(MethodAttributes.SpecialName) || method.GetGenericParameters().Count != 0 ||
            type.GetGenericParameters().Count != 0 || !HeapReader.Platform(md, type.BaseType, "Object") ||
            (type.Attributes & (TypeAttributes.Interface | TypeAttributes.Import | TypeAttributes.ExplicitLayout)) != 0 ||
            instance && type.Attributes.HasFlag(TypeAttributes.Abstract))
            throw new Unsupported("Expected a concrete direct entry on an ordinary class");

        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().RawValue != (instance ? 0x20 : 0))
            throw new Unsupported("Unsupported entry calling convention");
        int count = signature.ReadCompressedInteger();
        var values = new List<PrefixValue>();
        var inputs = ImmutableArray.CreateBuilder<StorageInput>();
        if (instance) values.Add(PrefixValue.This);
        for (int i = -1; i < count; i++)
        {
            budget.Charge();
            // Preserve CLASS vs VALUETYPE. No generic substitution, pointers or
            // byrefs. The return type is consumed but not used as an argument.
            byte element = signature.ReadByte();
            if (i < 0 && element == (byte)SignatureTypeCode.Void) continue;
            StorageInput input;
            if (element == (byte)SignatureTypeCode.SZArray && IsScalar(signature.ReadByte()))
                input = i == 0 ? StorageInput.SingleElementArray : StorageInput.Null;
            else if (IsScalar(element)) input = StorageInput.Zero;
            else if (element is (byte)SignatureTypeCode.Object or (byte)SignatureTypeCode.String ||
                     element == 0x12 && signature.ReadTypeHandle().Kind is HandleKind.TypeReference or HandleKind.TypeDefinition)
                input = StorageInput.Null;
            else throw new Unsupported("Unsupported direct-entry type");
            if (i < 0) continue;
            inputs.Add(input);
            values.Add(input switch
            {
                StorageInput.SingleElementArray => PrefixValue.Vector,
                StorageInput.Zero => PrefixValue.Zero,
                _ => PrefixValue.Other
            });
        }
        if (signature.RemainingBytes != 0) throw new Unsupported("Trailing signature data");

        var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
        var path = ImmutableArray.CreateBuilder<int>();
        var stack = new Stack<PrefixValue>();
        while (il.RemainingBytes != 0)
        {
            budget.Charge();
            path.Add(il.Offset);
            int opcode = il.ReadByte();
            if (opcode == 0xfe) opcode = 0xfe00 | il.ReadByte();
            var op = (ILOpCode)opcode;
            switch (op)
            {
                case ILOpCode.Nop: break;
                case ILOpCode.Dup:
                    if (!stack.TryPeek(out var top)) throw new Unsupported("Empty stack");
                    stack.Push(top); break;
                case ILOpCode.Pop: Pop(); break;
                case >= ILOpCode.Ldarg_0 and <= ILOpCode.Ldarg_3:
                    stack.Push(values[opcode - (int)ILOpCode.Ldarg_0]); break;
                case ILOpCode.Ldarg_s: stack.Push(values[il.ReadByte()]); break;
                case ILOpCode.Ldarg: stack.Push(values[il.ReadUInt16()]); break;
                case ILOpCode.Ldc_i4_0: stack.Push(PrefixValue.Zero); break;
                case ILOpCode.Ldnull:
                case >= ILOpCode.Ldc_i4_m1 and <= ILOpCode.Ldc_i4_8:
                    stack.Push(PrefixValue.Other); break;
                case ILOpCode.Ldc_i4_s: PushInt(il.ReadSByte()); break;
                case ILOpCode.Ldc_i4: PushInt(il.ReadInt32()); break;
                case ILOpCode.Ldc_r4: il.ReadSingle(); stack.Push(PrefixValue.Other); break;
                case ILOpCode.Ldc_i8 or ILOpCode.Ldc_r8: il.ReadInt64(); stack.Push(PrefixValue.Other); break;
                case ILOpCode.Ldfld or ILOpCode.Ldsfld or ILOpCode.Stfld or ILOpCode.Stsfld:
                {
                    bool write = op is ILOpCode.Stfld or ILOpCode.Stsfld;
                    bool shared = op is ILOpCode.Ldsfld or ILOpCode.Stsfld;
                    int token = il.ReadInt32();
                    var handle = MetadataTokens.EntityHandle(token);
                    if (handle.Kind != HandleKind.FieldDefinition || handle.IsNil)
                        throw new Unsupported("Expected a field definition");
                    var field = md.GetFieldDefinition((FieldDefinitionHandle)handle);
                    if (field.GetDeclaringType() != owner || field.Attributes.HasFlag(FieldAttributes.Static) != shared ||
                        field.Attributes.HasFlag(FieldAttributes.Literal) ||
                        write && field.Attributes.HasFlag(FieldAttributes.InitOnly))
                        throw new Unsupported("Unsupported field or declaring type");
                    if (write) Pop();
                    if (!shared && Pop() != PrefixValue.This)
                        throw new Unsupported("No successful field access for this input");
                    return Success(write, field: token);
                }
                case ILOpCode.Ldlen:
                case >= ILOpCode.Ldelem_i1 and <= ILOpCode.Ldelem_r8:
                case >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_r8:
                {
                    bool write = op is >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_r8;
                    if (write) Pop();
                    if (op != ILOpCode.Ldlen && Pop() != PrefixValue.Zero)
                        throw new Unsupported("Array index is not known to be zero");
                    if (Pop() != PrefixValue.Vector)
                        throw new Unsupported("No successful array access for this input");
                    return Success(write, array: 0, index: op == ILOpCode.Ldlen ? null : 0);
                }
                default:
                    // This includes calls, branches, potentially throwing
                    // computations and prefixes affecting the next instruction.
                    throw new Unsupported($"Unresolved prefix at IL_{path[^1]:X4}: {op}");
            }
        }
        throw new Unsupported("No witnessed operation");

        static bool IsScalar(byte code) => code is >= (byte)SignatureTypeCode.Boolean and <= (byte)SignatureTypeCode.Double;
        PrefixValue Pop() => stack.TryPop(out var value) ? value : throw new Unsupported("Empty stack");
        void PushInt(int n) => stack.Push(n == 0 ? PrefixValue.Zero : PrefixValue.Other);
        StorageAccessWitness Success(bool write, int? field = null, int? array = null, int? index = null)
        {
            budget.Charge(path.Count + inputs.Count);
            return new(subject, write ? StorageAccess.Write : StorageAccess.Read, path.ToImmutable(),
                instance ? MetadataTokens.GetToken(owner) : null, inputs.ToImmutable(), field, array, index);
        }
    }
}
