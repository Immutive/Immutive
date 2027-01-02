using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>A necessary condition for an explicit access in one activation.
/// A candidate is neither a successful operation nor a promise of normal return.</summary>
public sealed class StorageReturnCondition
{
    private readonly ImmutableArray<StorageGap> first;
    public Verdict NoAccessBeforeCall => first.IsDefault ? Verdict.Unknown : Verdict.Proved;
    public Verdict NoAccessInBody => !first.IsDefault && first.IsEmpty ? Verdict.Proved : Verdict.Unknown;

    /// <summary>Available only when NoAccessBeforeCall is Proved. If the access
    /// occurs, the first transfer from this activation must have returned normally
    /// at one of these positions. Empty proves absence in this activation.
    /// Direct calls are UnexpandedCall here even if the subject followed them.</summary>
    public ImmutableArray<StorageGap> FirstReturns => first.IsDefault
        ? throw new InvalidOperationException("Check NoAccessBeforeCall first") : first;

    internal static StorageReturnCondition Unknown { get; } = new(default);
    internal static StorageReturnCondition Absent { get; } = new([]);
    internal StorageReturnCondition(ImmutableArray<StorageGap> first) => this.first = first;
}

/// <summary>Properties of the entry body only. Excludes operations in callees
/// (including recursive activations), which can occur even if they never return.</summary>
public sealed class StorageBodyFlow
{
    public StorageEffectSummary Subject { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    public StorageReturnCondition Read { get; } = StorageReturnCondition.Unknown;
    public StorageReturnCondition Write { get; } = StorageReturnCondition.Unknown;

    internal StorageBodyFlow(StorageEffectSummary subject, AnalysisOptions options, CancellationToken token)
    {
        Subject = subject;
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            var result = IlModule.BodyFlow(subject, budget);
            budget.Charge(0);
            (Read, Write) = result;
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
    // One temporary graph, two may bits per point. Keep edge positions distinct
    // even when two instructions name the same MethodDef.
    private sealed class FlowPoint(int start, int end, StorageAccess access, StorageGap? call)
    {
        internal readonly int Start = start, End = end;
        internal readonly StorageGap? Call = call;
        internal StorageAccess Later = access;
        internal int Previous = -1;
        internal bool Prefix;
    }

    internal static (StorageReturnCondition, StorageReturnCondition) BodyFlow(
        StorageEffectSummary subject, AnalysisBudget budget)
    {
        using var pe = new PEReader(subject.Image);
        var md = pe.GetMetadataReader();
        int id = subject.DefinitionToken;
        var method = StorageMethod(md, id);
        var block = pe.GetMethodBody(method.RelativeVirtualAddress);
        if (!block.ExceptionRegions.IsEmpty) throw new Unsupported("Exception handlers in entry body");
        if (subject.NoReadInBody == Verdict.Proved && subject.NoWriteInBody == Verdict.Proved)
            return (StorageReturnCondition.Absent, StorageReturnCondition.Absent);

        var il = block.GetILReader();
        var graph = new Dictionary<int, FlowPoint>();
        var targets = new List<int>();
        bool constrained = false;
        while (il.RemainingBytes > 0)
        {
            budget.Charge();
            int pc = il.Offset, start = targets.Count;
            var op = StorageOpcode(ref il, out var instruction);
            StorageGap? call = null;
            if (StorageTransfer(op))
            {
                int operand = il.ReadInt32();
                var kind = Transfer(md, op, operand, constrained) ?? StorageGapKind.UnexpandedCall;
                call = new(subject.Version, id, pc, kind, operand);
            }
            else if (op == ILOpCode.Switch)
            {
                int count = il.ReadInt32();
                if (count < 0 || count > il.RemainingBytes / 4) throw new Unsupported("Invalid switch size");
                int end = il.Offset + 4 * count;
                for (int i = 0; i < count; i++)
                {
                    budget.Charge();
                    targets.Add(checked(end + il.ReadInt32()));
                }
            }
            else if (op.IsBranch())
            {
                int delta = op.GetBranchOperandSize() == 1 ? il.ReadSByte() : il.ReadInt32();
                targets.Add(checked(il.Offset + delta));
            }
            else SkipOperand(ref il, instruction.OperandType, budget);
            if (op != ILOpCode.Jmp && instruction.FlowControl is not
                (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                targets.Add(il.Offset);
            graph.Add(pc, new(start, targets.Count, ExplicitAccess(op), call));
            if (op == ILOpCode.Constrained) constrained = true;
            else if (instruction.OpCodeType != OpCodeType.Prefix) constrained = false;
        }

        // First close the entry prefix WITHOUT normal-return edges. An event
        // here cannot require any return. A jmp has no continuation.
        var work = new Stack<FlowPoint>();
        var first = new List<FlowPoint>();
        StorageAccess before = StorageAccess.None;
        work.Push(graph[0]);
        while (work.TryPop(out var point))
        {
            budget.Charge();
            if (point.Prefix) continue;
            point.Prefix = true;
            before |= point.Later;
            if (point.Call.HasValue)
            {
                if (point.Start != point.End) first.Add(point);
                continue;
            }
            for (int i = point.Start; i < point.End; i++)
            {
                if ((i & 255) == 0) budget.Charge(0);
                work.Push(Lookup(targets[i]));
            }
        }
        if (first.Count > 0 && before != (StorageAccess.Read | StorageAccess.Write))
        {
            // Reverse reachability MAY use every normal-return edge. A bit
            // propagates around cycles, including back to a previously visited call.
            var incoming = new (FlowPoint From, int Next)[targets.Count];
            foreach (var point in graph.Values)
            {
                budget.Charge();
                if (point.Later != StorageAccess.None) work.Push(point);
                for (int i = point.Start; i < point.End; i++)
                {
                    if ((i & 255) == 0) budget.Charge(0);
                    var next = Lookup(targets[i]);
                    incoming[i] = (point, next.Previous);
                    next.Previous = i;
                }
            }
            while (work.TryPop(out var point))
            {
                for (int j = point.Previous; j >= 0; j = incoming[j].Next)
                {
                    budget.Charge();
                    var from = incoming[j].From;
                    if ((point.Later & ~from.Later) == 0) continue;
                    from.Later |= point.Later;
                    work.Push(from);
                }
            }
        }
        return (For(StorageAccess.Read), For(StorageAccess.Write));

        FlowPoint Lookup(int offset) => graph.TryGetValue(offset, out var node) ? node :
            throw new Unsupported("Invalid storage branch target");

        StorageReturnCondition For(StorageAccess access)
        {
            if ((before & access) != 0) return StorageReturnCondition.Unknown;
            ImmutableArray<StorageGap>.Builder? result = null;
            foreach (var site in first)
            {
                budget.Charge();
                if ((Lookup(targets[site.Start]).Later & access) != 0)
                    (result ??= ImmutableArray.CreateBuilder<StorageGap>()).Add(site.Call!.Value);
            }
            return result == null ? StorageReturnCondition.Absent : new(result.ToImmutable());
        }
    }
}
