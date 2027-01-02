using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class IlModule
{
    // Per immutable image. Retain only fully decoded local facts, never the
    // result of traversing part of a cycle or a caller's hypothesis.
    private ConcurrentDictionary<int, StorageBody>? storageBodies;
    internal int StorageBodyCount => storageBodies?.Count ?? 0;

    internal StorageEffectSummary StorageEffects(int root, AnalysisBudget budget, StorageTraversal traversal, AnalysisOptions options)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        CheckImplementation(md, StorageEffectSummary.Key(root));
        var cache = LazyInitializer.EnsureInitialized(ref storageBodies);
        var bodies = new Dictionary<int, StorageBody>();
        var pending = new Stack<int>();
        int reused = 0;
        pending.Push(root);
        while (pending.TryPop(out int id))
        {
            budget.Charge();
            if (bodies.ContainsKey(id)) continue;
            if (cache.TryGetValue(id, out var body))
            {
                // Equal work limits must not depend on the history of queries.
                budget.Charge(body.DecodeWork);
                reused++;
            }
            else
            {
                body = DecodeStorage(pe, md, id, budget);
                cache.TryAdd(id, body);
            }
            // Once both unconditional absence proofs are blocked, expanding
            // this body's callees cannot recover either. Preserve the cuts on
            // the query's copy so that callers can inspect and recompose them.
            bool stop = traversal == StorageTraversal.Local || traversal == StorageTraversal.Absence &&
                (!body.Gaps.IsEmpty || body.Access == (StorageAccess.Read | StorageAccess.Write));
            if (stop && !body.Calls.IsEmpty)
            {
                budget.Charge(body.Gaps.Length + body.Calls.Length);
                body = body with { Gaps = body.Gaps.AddRange(body.Calls), Calls = [],
                    PrefixCalls = 0, Prefix = body.BeforeFirstCall };
            }
            bodies.Add(id, body);
            budget.Charge(body.Calls.Length);
            foreach (var call in body.Calls) pending.Push(call.Operand);
        }
        return new(root, Version, image, bodies, reused, budget, options);
    }

    private static MethodDefinition StorageMethod(MetadataReader md, int id)
    {
        int row = id & 0x00ffffff;
        if ((id >> 24) != 6 || row == 0 || row > md.MethodDefinitions.Count)
            throw new Unsupported("Expected an image-local MethodDef token");
        return md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(row));
    }

    private static bool ManagedBody(MethodDefinition m)
    {
        const MethodImplAttributes allowed = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
            MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
        return m.RelativeVirtualAddress != 0 &&
            (m.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) == 0 &&
            (m.ImplAttributes & ~allowed) == 0;
    }

    private static StorageGapKind? Transfer(MetadataReader md, ILOpCode op, int operand, bool constrained)
    {
        if (constrained) return StorageGapKind.ConstrainedCall;
        if (op is ILOpCode.Calli or ILOpCode.Jmp) return StorageGapKind.IndirectCall;
        // MemberRef and MethodSpec may name local bodies too. Keep them open
        // until the scope, generic context and signature have been checked.
        if ((operand >> 24) != 6) return StorageGapKind.ExternalCall;
        var target = StorageMethod(md, operand);
        if (op == ILOpCode.Callvirt && target.Attributes.HasFlag(MethodAttributes.Virtual))
            return StorageGapKind.VirtualCall;
        return ManagedBody(target) ? null : StorageGapKind.RuntimeBody;
    }

    // Same framework operand table as Purity's FrameworkInventory. Only the
    // framework constants are reflected over. Input images are PE data.
    private static class StorageOpcodes
    {
        internal static readonly Dictionary<ILOpCode, OpCode> Table = typeof(OpCodes)
            .GetFields(BindingFlags.Static | BindingFlags.Public).Where(f => f.FieldType == typeof(OpCode))
            .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(op => unchecked((ILOpCode)op.Value));
    }

    private StorageBody DecodeStorage(PEReader pe, MetadataReader md, int id, AnalysisBudget budget)
    {
        long start = budget.Work;
        budget.Charge();
        var method = StorageMethod(md, id);
        if (!ManagedBody(method)) throw new Unsupported("Expected an ordinary managed IL body");
        var block = pe.GetMethodBody(method.RelativeVirtualAddress);
        var il = block.GetILReader();
        if (il.Length == 0) throw new Unsupported("Empty IL body");
        var sites = ImmutableArray.CreateBuilder<StorageSite>();
        var gaps = ImmutableArray.CreateBuilder<StorageGap>();
        var calls = ImmutableArray.CreateBuilder<StorageGap>();
        StorageAccess? beforeFirstCall = null;
        StorageAccess access = StorageAccess.None, prefix = StorageAccess.None;
        int prefixCalls = 0;
        bool cut = false, straight = block.ExceptionRegions.IsEmpty, constrained = false;
        while (il.RemainingBytes > 0)
        {
            budget.Charge();
            int offset = il.Offset;
            int value = il.ReadByte();
            if (value == 0xfe) value = 0xfe00 | il.ReadByte();
            var op = (ILOpCode)value;
            if (!StorageOpcodes.Table.TryGetValue(op, out var instruction) || !Enum.IsDefined(op))
                throw new Unsupported("Unsupported IL opcode in storage query");
            var effect = ExplicitAccess(op);
            if (effect != StorageAccess.None)
            {
                access |= effect;
                sites.Add(new(id, offset, effect));
            }

            if (op is ILOpCode.Call or ILOpCode.Callvirt or ILOpCode.Calli or ILOpCode.Jmp or ILOpCode.Newobj)
            {
                int operand = il.ReadInt32();
                if (straight) beforeFirstCall ??= access;
                if (Transfer(md, op, operand, constrained) is { } gap)
                {
                    gaps.Add(new(Version, id, offset, gap, operand));
                    if (straight && !cut)
                    {
                        // Only this activation's lexical suffix is cut. A
                        // known caller may still continue after this call.
                        cut = true;
                        prefix = access;
                        prefixCalls = calls.Count;
                    }
                }
                else calls.Add(new(Version, id, offset, StorageGapKind.UnexpandedCall, operand));
            }
            else
            {
                if (instruction.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch)
                    straight = false;
                SkipOperand(ref il, instruction.OperandType, budget);
            }
            if (op == ILOpCode.Constrained) constrained = true;
            else if (instruction.OpCodeType != OpCodeType.Prefix) constrained = false;
        }
        budget.Charge(calls.Count + gaps.Count + sites.Count);
        return new(access, cut ? prefix : access, sites.ToImmutable(), gaps.ToImmutable(), calls.ToImmutable(),
            cut ? prefixCalls : calls.Count, beforeFirstCall ?? access, checked((int)(budget.Work - start)));
    }

    private static void SkipOperand(ref BlobReader il, OperandType type, AnalysisBudget budget)
    {
        int size = type switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI or OperandType.InlineMethod or
                OperandType.InlineSig or OperandType.InlineString or OperandType.InlineTok or OperandType.InlineType or
                OperandType.ShortInlineR => 4,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => checked(il.ReadInt32() * 4),
            _ => throw new Unsupported("Unsupported IL operand in storage query")
        };
        if (size < 0 || size > il.RemainingBytes) throw new Unsupported("Invalid IL operand size");
        if (type == OperandType.InlineSwitch) budget.Charge(size / 4);
        il.Offset += size;
    }

    // Overcount address formation as a possible read, and boxing as a possible
    // copy. Transfers are processed separately, including constructors.
    private static StorageAccess ExplicitAccess(ILOpCode op) => op switch
    {
        ILOpCode.Ldfld or ILOpCode.Ldsfld or ILOpCode.Ldflda or ILOpCode.Ldsflda or
        ILOpCode.Ldelema or ILOpCode.Ldelem or ILOpCode.Ldlen or ILOpCode.Ldobj or
        ILOpCode.Unbox or ILOpCode.Unbox_any or
        >= ILOpCode.Ldind_i1 and <= ILOpCode.Ldind_ref or
        >= ILOpCode.Ldelem_i1 and <= ILOpCode.Ldelem_ref => StorageAccess.Read,
        ILOpCode.Stfld or ILOpCode.Stsfld or ILOpCode.Stind_i or ILOpCode.Stobj or
        ILOpCode.Stelem or ILOpCode.Initobj or ILOpCode.Initblk or
        >= ILOpCode.Stind_ref and <= ILOpCode.Stind_r8 or
        >= ILOpCode.Stelem_i and <= ILOpCode.Stelem_ref => StorageAccess.Write,
        // A constrained call may dereference the receiver and box a value
        // before entering a target (ECMA-335 III.2.1).
        ILOpCode.Cpblk or ILOpCode.Cpobj or ILOpCode.Box or ILOpCode.Constrained =>
            StorageAccess.Read | StorageAccess.Write,
        _ => StorageAccess.None
    };
}
