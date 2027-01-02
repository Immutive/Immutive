using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Argument values for a concrete direct-entry prefix. The array is a
/// fresh zero-initialized vector of the exact declared primitive element type.</summary>
public enum StorageInput { Zero, Null, SingleElementArray }

/// <summary>Use a non-null object of the given class, or the managed
/// address of a dedicated, writable, zero-initialized local of that struct.
/// Neither input requires executing a constructor.</summary>
public enum StorageReceiverKind { ExactObject, LocalAddress }

/// <summary>Direct-entry this and its TypeDef in the witness image.</summary>
public readonly record struct StorageReceiver(StorageReceiverKind Kind, int TypeToken);

/// <summary>A successful operation in the subject's own activation. Replay the
/// offsets in order on the identified image with the indicated receiver and
/// explicit arguments. Initial field contents do not affect the first access.
/// This does not establish reachability from application code.</summary>
public sealed class StorageAccessWitness
{
    public string Version { get; }
    public StorageSite Site { get; }
    public ImmutableArray<int> InstructionOffsets { get; }
    /// <summary>Null for static methods, including those on structs.</summary>
    public StorageReceiver? Receiver { get; }
    /// <summary>Image-local TypeDef. Use Receiver?.Kind to distinguish object and address.</summary>
    public int? ReceiverType => Receiver?.TypeToken;
    public ImmutableArray<StorageInput> Arguments { get; }
    public int? FieldToken { get; }
    /// <summary>Zero-based explicit argument number, excluding this.</summary>
    public int? ArrayParameter { get; }
    /// <summary>Null for an array length or a field.</summary>
    public int? ElementIndex { get; }

    internal StorageAccessWitness(StorageEffectSummary subject, StorageAccess access, ImmutableArray<int> path,
        StorageReceiver? receiver, ImmutableArray<StorageInput> arguments, int? field, int? array, int? index)
    {
        Version = subject.Version;
        Site = new(subject.DefinitionToken, path[^1], access);
        InstructionOffsets = path;
        Receiver = receiver;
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
        bool instance = !method.Attributes.HasFlag(MethodAttributes.Static);
        if (method.Attributes.HasFlag(MethodAttributes.SpecialName) || method.GetGenericParameters().Count != 0)
            throw new Unsupported("Unsupported direct-entry method");
        var receiver = EntryReceiver(md, owner, instance, budget);

        var signature = md.GetBlobReader(method.Signature);
        if (signature.ReadSignatureHeader().RawValue != (instance ? 0x20 : 0))
            throw new Unsupported("Unsupported entry calling convention");
        int count = signature.ReadCompressedInteger();
        // The return value is not an IL argument, even when the native ABI
        // uses a hidden buffer. Preserve the old unit cost for simple types.
        budget.Charge();
        var probe = signature;
        byte result = probe.ReadByte();
        bool simple = result == (byte)SignatureTypeCode.Void ||
            TryInputType(md, ref probe, result, out _);
        if (simple) signature = probe;
        else
        {
            // Only charge the full blob for shapes we can actually inspect.
            // In particular a byref return fails here at the original cost.
            if (result is not ((byte)SignatureTypeKind.ValueType or (byte)SignatureTypeCode.GenericTypeInstance or
                (byte)SignatureTypeCode.SZArray or (byte)SignatureTypeCode.Array or
                (byte)SignatureTypeCode.IntPtr or (byte)SignatureTypeCode.UIntPtr))
                throw new Unsupported("Unsupported direct-entry type");
            // Prepay all signature bytes, including the header and arguments.
            budget.Charge(signature.Length - 1);
            ReadClosedType(md, ref signature, budget);
        }
        var values = new List<PrefixValue>();
        var inputs = ImmutableArray.CreateBuilder<StorageInput>();
        if (instance) values.Add(PrefixValue.This);
        for (int i = 0; i < count; i++)
        {
            budget.Charge(simple ? 1 : 0);
            byte element = signature.ReadByte();
            if (!TryInputType(md, ref signature, element, out var input))
                throw new Unsupported("Unsupported direct-entry type");
            if (i != 0 && input == StorageInput.SingleElementArray) input = StorageInput.Null;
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

        PrefixValue Pop() => stack.TryPop(out var value) ? value : throw new Unsupported("Empty stack");
        void PushInt(int n) => stack.Push(n == 0 ? PrefixValue.Zero : PrefixValue.Other);
        StorageAccessWitness Success(bool write, int? field = null, int? array = null, int? index = null)
        {
            budget.Charge(path.Count + inputs.Count);
            return new(subject, write ? StorageAccess.Write : StorageAccess.Read, path.ToImmutable(),
                receiver, inputs.ToImmutable(), field, array, index);
        }
    }

    private static StorageReceiver? EntryReceiver(MetadataReader md, TypeDefinitionHandle owner,
        bool instance, AnalysisBudget budget)
    {
        static bool Ordinary(TypeDefinition t) => t.GetGenericParameters().Count == 0 &&
            (t.Attributes & (TypeAttributes.Interface | TypeAttributes.Import | TypeAttributes.ExplicitLayout)) == 0;

        var type = md.GetTypeDefinition(owner);
        if (!Ordinary(type) || instance && type.Attributes.HasFlag(TypeAttributes.Abstract))
            throw new Unsupported("Unsupported direct-entry declaring type");

        var parent = type.BaseType;
        var kind = StorageReceiverKind.ExactObject;
        if (HeapReader.Platform(md, parent, "ValueType"))
        {
            var attributes = type.GetCustomAttributes();
            budget.Charge(attributes.Count);
            if (!type.Attributes.HasFlag(TypeAttributes.Sealed) || type.Attributes.HasFlag(TypeAttributes.Abstract) ||
                HasAttribute(md, attributes, "IsByRefLikeAttribute"))
                throw new Unsupported("Unsupported direct-entry struct");
            kind = StorageReceiverKind.LocalAddress;
        }
        else
        {
            // Intermediate classes can be abstract. Never substitute a base
            // TypeDef for the actual receiver or the owner of a field.
            int remaining = md.TypeDefinitions.Count;
            while (parent.Kind == HandleKind.TypeDefinition && !parent.IsNil)
            {
                budget.Charge();
                if (--remaining == 0) throw new Unsupported("Cyclic direct-entry ancestry");
                var ancestor = md.GetTypeDefinition((TypeDefinitionHandle)parent);
                if (!Ordinary(ancestor)) throw new Unsupported("Unsupported direct-entry ancestor");
                parent = ancestor.BaseType;
            }
            if (!HeapReader.Platform(md, parent, "Object"))
                throw new Unsupported("Unresolved direct-entry base type");
        }
        return instance ? new StorageReceiver(kind, MetadataTokens.GetToken(owner)) : null;
    }

    private static bool IsScalar(byte code) =>
        code is >= (byte)SignatureTypeCode.Boolean and <= (byte)SignatureTypeCode.Double;

    // Use the raw tag: ReadSignatureTypeCode merges CLASS and VALUETYPE.
    // A closed type alone is insufficient to choose a concrete argument.
    private static bool TryInputType(MetadataReader md, ref BlobReader sig, byte tag, out StorageInput input)
    {
        if (IsScalar(tag)) input = StorageInput.Zero;
        else if (tag == (byte)SignatureTypeCode.SZArray && IsScalar(sig.ReadByte()))
            input = StorageInput.SingleElementArray;
        else
        {
            input = StorageInput.Null;
            if (tag == (byte)SignatureTypeKind.Class) ReadNamedType(md, ref sig);
            else if (tag is not ((byte)SignatureTypeCode.String or (byte)SignatureTypeCode.Object)) return false;
        }
        return true;
    }

    private static void ReadNamedType(MetadataReader md, ref BlobReader sig)
    {
        var handle = sig.ReadTypeHandle();
        int rows = handle.Kind switch
        {
            HandleKind.TypeDefinition => md.TypeDefinitions.Count,
            HandleKind.TypeReference => md.TypeReferences.Count,
            _ => 0
        };
        if (handle.IsNil || MetadataTokens.GetRowNumber(handle) > rows)
            throw new Unsupported("Expected a named type");
    }

    // ECMA-335 II.23.2. Consume exactly one closed type under the existing
    // valid, bound IL assumption. No type loading or construction. Avoid
    // unbounded recursion and allocations based on encoded list lengths.
    private static void ReadClosedType(MetadataReader md, ref BlobReader sig, AnalysisBudget budget, int depth = 0)
    {
        budget.Charge(0);
        if (depth >= 32) throw new Unsupported("Return type nesting limit");
        byte tag = sig.ReadByte();
        if (IsScalar(tag)) return;
        switch ((SignatureTypeCode)tag)
        {
            case SignatureTypeCode.String or SignatureTypeCode.Object or
                SignatureTypeCode.IntPtr or SignatureTypeCode.UIntPtr: return;
            case (SignatureTypeCode)SignatureTypeKind.Class or (SignatureTypeCode)SignatureTypeKind.ValueType:
                ReadNamedType(md, ref sig);
                return;
            case SignatureTypeCode.GenericTypeInstance:
                if (sig.ReadByte() is not ((byte)SignatureTypeKind.Class or (byte)SignatureTypeKind.ValueType))
                    throw new Unsupported("Expected a named generic type");
                ReadNamedType(md, ref sig);
                int arity = sig.ReadCompressedInteger();
                if (arity == 0) throw new Unsupported("Missing type arguments");
                for (int i = 0; i < arity; i++) ReadClosedType(md, ref sig, budget, depth + 1);
                return;
            case SignatureTypeCode.SZArray:
                ReadClosedType(md, ref sig, budget, depth + 1);
                return;
            case SignatureTypeCode.Array:
                ReadClosedType(md, ref sig, budget, depth + 1);
                int rank = sig.ReadCompressedInteger(), sizes = sig.ReadCompressedInteger();
                if (rank is < 1 or > 32 || sizes > rank) throw new Unsupported("Unsupported array shape");
                for (int i = 0; i < sizes; i++) sig.ReadCompressedInteger();
                int bounds = sig.ReadCompressedInteger();
                if (bounds > rank) throw new Unsupported("Unsupported array bounds");
                for (int i = 0; i < bounds; i++) sig.ReadCompressedSignedInteger();
                return;
            default: throw new Unsupported("Unsupported direct-entry type");
        }
    }
}
