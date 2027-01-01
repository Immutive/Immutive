using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Potential effect in the linked body, not a feasibility witness.</summary>
public readonly record struct HeapEffectSite(string Method, string Site);

/// <summary>Over-approximation on every well-typed entry heap and all inputs
/// under Subject's prerequisites. Absence is universal. A nonempty set need
/// not be realizable, even if the translation and fixed point are complete.</summary>
public sealed class HeapEffectSummary : ISemanticSummary
{
    public HeapSummary Subject { get; }
    public string Method => Subject.Method;
    public HeapModel Model => Subject.Model;
    public string ExecutionAssumptions => Subject.ExecutionAssumptions;
    public TypeInitialization? RequiredInitialization => Subject.RequiredInitialization;
    public ImmutableArray<Dependency> Dependencies => Subject.Dependencies;
    public ImmutableArray<TypeInitialization> RequiredInitializations => Subject.RequiredInitializations;
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    public int Iterations { get; }
    private readonly ImmutableArray<HeapEffectSite> reads, writes, publications;
    public ImmutableArray<HeapEffectSite> PossibleExternalReads =>
        Complete ? reads : throw new InvalidOperationException(Reason);
    public ImmutableArray<HeapEffectSite> PossibleExternalWrites =>
        Complete ? writes : throw new InvalidOperationException(Reason);
    /// <summary>Possible first edges from outside to new objects, including
    /// the entry method's return. Subsequent detachment is not a kill.</summary>
    public ImmutableArray<HeapEffectSite> PossiblePublications =>
        Complete ? publications : throw new InvalidOperationException(Reason);
    /// <summary>No explicit read event on entry storage. An implicit bounds
    /// check can still depend on an array length.</summary>
    public Verdict NoExternalRead => Absence(reads);
    public Verdict NoExternalWrite => Absence(writes);
    public Verdict NoEscape => Absence(publications);

    private Verdict Absence(ImmutableArray<HeapEffectSite> sites) =>
        Complete && sites.IsEmpty ? Verdict.Proved : Verdict.Unknown;

    internal HeapEffectSummary(HeapSummary subject, AnalysisOptions options, CancellationToken token)
    {
        Subject = subject;
        var d = new AnalysisBudget(options, token);
        try
        {
            d.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            var analysis = new HeapRegions(subject, d);
            Iterations = analysis.Solve();
            d.Charge(analysis.Reads.Count + analysis.Writes.Count + analysis.Publications.Count);
            (reads, writes, publications) = ([.. analysis.Reads], [.. analysis.Writes], [.. analysis.Publications]);
            d.Charge(0);
        }
        catch (Exception e) when (e is Unsupported or OverflowException) { Reason = e.Message; }
        Work = d.Work;
    }
}

public sealed partial class HeapSummary
{
    /// <summary>Check external effects without specifying a concrete input.
    /// Includes exceptional prefixes and possible effects inside loops.</summary>
    public HeapEffectSummary AnalyzeEffects(AnalysisOptions? options = null, CancellationToken token = default) =>
        new(this, options ?? Options, token);
}

// Flow-insensitive inclusion constraints. A frame stands for every activation
// of a declaration within this query. The bit for the entry heap includes all
// old identities. Bits 1..62 identify allocation sites, the last bit merges
// any additional sites. Each site can summarize any number of concrete IDs.
internal sealed class HeapRegions(HeapSummary root, AnalysisBudget budget)
{
    private const ulong Entry = 1;
    internal readonly HashSet<HeapEffectSite> Reads = [], Writes = [], Publications = [];
    private readonly Dictionary<HeapSummary, Frame> frames = [];
    private readonly Dictionary<(ulong Region, string Field), ulong> fields = [];
    private readonly Dictionary<(HeapSummary Method, int Pc), ulong> sites = [];
    private bool changed;

    private sealed class Frame(HeapBody body)
    {
        internal readonly ulong[] Slots = new ulong[checked(body.Parameters.Length + body.Locals)];
        internal ulong Returns;
        internal readonly Dictionary<int, Slot[]> Incoming = [];
    }

    // A frame address can carry a reference assignment in C# until Write.
    // A pointer saved or passed across an instruction sequence is ref int
    // in this fragment, so its owner's region suffices for possible effects.
    private readonly record struct Slot(ulong Points, string? Field = null, int FrameSlot = -1);

    internal int Solve()
    {
        var pending = new Queue<HeapSummary>();
        pending.Enqueue(root);
        while (pending.TryDequeue(out var method))
        {
            budget.Charge();
            if (frames.ContainsKey(method)) continue;
            var body = method.Body!;
            budget.Charge(checked(body.Parameters.Length + body.Locals + body.Code.Length));
            var frame = new Frame(body);
            frames.Add(method, frame);
            if (method == root)
                for (int i = 0; i < body.Parameters.Length; i++)
                    if (body.Parameters[i] != "int") frame.Slots[i] = Entry;
            foreach (var child in method.Calls.Values) pending.Enqueue(child);
        }

        int passes = 0;
        do
        {
            changed = false;
            passes++;
            foreach (var (method, frame) in frames) Visit(method, frame);
        } while (changed);
        return passes;
    }

    private void Include(ref ulong target, ulong value)
    {
        if ((target | value) == target) return;
        target |= value;
        changed = true;
    }

    private ulong Fresh(HeapSummary method, int pc)
    {
        if (!sites.TryGetValue((method, pc), out var region))
            sites.Add((method, pc), region = 1UL << Math.Min(63, sites.Count + 1));
        return region;
    }

    private void Write(Slot target, ulong value, HeapEffectSite site, Frame frame)
    {
        if (target.FrameSlot >= 0)
        {
            Include(ref frame.Slots[target.FrameSlot], value);
            return;
        }
        if ((target.Points & Entry) != 0)
        {
            Writes.Add(site);
            if ((value & ~Entry) != 0) Publications.Add(site);
        }
        if (value == 0) return;
        if (target.Field == null) throw new Unsupported("Unresolved reference store");
        for (ulong bits = target.Points; bits != 0; bits &= bits - 1)
        {
            budget.Charge();
            var key = (bits & unchecked(0UL - bits), target.Field);
            ulong previous = fields.GetValueOrDefault(key);
            if ((previous | value) == previous) continue;
            fields[key] = previous | value;
            changed = true;
        }
    }

    private ulong Read(Slot target, HeapEffectSite site, Frame frame)
    {
        if (target.FrameSlot >= 0) return frame.Slots[target.FrameSlot];
        if ((target.Points & Entry) != 0) Reads.Add(site);
        if (target.Field == null) return 0; // int, array length or int[] element
        ulong value = target.Points & Entry; // unknown entry reference or fresh default null
        for (ulong bits = target.Points; bits != 0; bits &= bits - 1)
        {
            budget.Charge();
            value |= fields.GetValueOrDefault((bits & unchecked(0UL - bits), target.Field));
        }
        return value;
    }

    // Remember stacks only at jump destinations. Roslyn can leave values
    // on a branch edge in optimized IL. Join all predecessors in stack order.
    private void Join(Frame frame, int pc, Stack<Slot> stack)
    {
        budget.Charge(stack.Count);
        if (!frame.Incoming.TryGetValue(pc, out var prior))
        {
            frame.Incoming.Add(pc, stack.ToArray());
            changed = true;
            return;
        }
        if (prior.Length != stack.Count) throw new Unsupported("Inconsistent stack height");
        int i = 0;
        foreach (var slot in stack)
        {
            ref var old = ref prior[i++];
            if (old.Field != slot.Field || old.FrameSlot != slot.FrameSlot)
                throw new Unsupported("Incompatible stack addresses");
            if ((old.Points | slot.Points) == old.Points) continue;
            old = old with { Points = old.Points | slot.Points };
            changed = true;
        }
    }

    private void Visit(HeapSummary method, Frame frame)
    {
        var body = method.Body!;
        int argc = body.Parameters.Length;
        var stack = new Stack<Slot>();
        Slot Pop() => stack.TryPop(out var item) ? item : throw new Unsupported("Missing stack operand");
        bool live = true;
        for (int pc = 0; pc < body.Code.Length; pc++)
        {
            budget.Charge();
            if (frame.Incoming.TryGetValue(pc, out var incoming))
            {
                if (live) Join(frame, pc, stack);
                budget.Charge(incoming.Length);
                stack.Clear();
                for (int i = incoming.Length - 1; i >= 0; i--) stack.Push(incoming[i]);
                live = true;
            }
            if (!live) continue;
            var op = body.Code[pc];
            var site = new HeapEffectSite(method.Method, op.Site);
            int k = op.Index;
            switch (op.Op)
            {
                case HeapOp.Nop: break;
                case HeapOp.Switch:
                    Pop();
                    foreach (int destination in op.Targets!)
                    {
                        budget.Charge();
                        Join(frame, destination, stack);
                    }
                    // The default (including negative indices) falls through.
                    break;
                case HeapOp.Branch or HeapOp.BranchTrue or HeapOp.BranchFalse:
                    if ((uint)k >= body.Code.Length) throw new Unsupported("Invalid branch target");
                    live = op.Op != HeapOp.Branch;
                    if (live) Pop();
                    Join(frame, k, stack);
                    break;
                case HeapOp.Argument: stack.Push(new(frame.Slots[k])); break;
                case HeapOp.Local: stack.Push(new(frame.Slots[argc + k])); break;
                case HeapOp.StoreArgument: Include(ref frame.Slots[k], Pop().Points); break;
                case HeapOp.StoreLocal: Include(ref frame.Slots[argc + k], Pop().Points); break;
                case HeapOp.ArgumentAddress or HeapOp.LocalAddress:
                    // IL admits private int cells only. Source additionally
                    // takes addresses of reference variables for assignments.
                    int index = op.Op == HeapOp.ArgumentAddress ? k : argc + k;
                    stack.Push(body.DefinitionToken == null ? new(0, FrameSlot: index) : new(0));
                    break;
                case HeapOp.Dup:
                    var top = Pop(); stack.Push(top); stack.Push(top); break;
                case HeapOp.Pop: Pop(); break;
                // Success preserves the identity. A failed isinst adds no
                // points. A throwing cast contributes no continuation, but
                // keep the possible successful path for this may analysis.
                case HeapOp.CastClass or HeapOp.IsInstance:
                    stack.Push(Pop()); break;
                case HeapOp.Not: Pop(); stack.Push(new(0)); break;
                case HeapOp.Null or HeapOp.Constant: stack.Push(new(0)); break;
                case HeapOp.Add or HeapOp.AddChecked or HeapOp.Sub or HeapOp.SubChecked or HeapOp.Less
                    or HeapOp.Greater or HeapOp.Equal or HeapOp.Shr or HeapOp.ShrMasked
                    or HeapOp.And or HeapOp.Or or HeapOp.Xor or HeapOp.GreaterUnsigned:
                    Pop(); Pop(); stack.Push(new(0)); break;
                case HeapOp.Read: stack.Push(new(Read(Pop(), site, frame))); break;
                case HeapOp.Write:
                    ulong value = Pop().Points;
                    Write(Pop(), value, site, frame); break;
                case HeapOp.Length:
                    Read(new(Pop().Points), site, frame);
                    stack.Push(new(0)); break;
                case HeapOp.Field or HeapOp.FieldAddress or HeapOp.StoreField:
                case HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic:
                case HeapOp.Element or HeapOp.ElementAddress or HeapOp.StoreElement:
                    bool store = op.Op is HeapOp.StoreField or HeapOp.StoreStatic or HeapOp.StoreElement;
                    ulong saved = store ? Pop().Points : 0;
                    if (op.Op is HeapOp.Element or HeapOp.ElementAddress or HeapOp.StoreElement) Pop();
                    ulong owner = op.Op is HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic
                        ? Entry : Pop().Points;
                    var address = new Slot(owner, HeapValue.Numeric(op.Type!) ? null : op.Name);
                    if (store) Write(address, saved, site, frame);
                    else if (op.Op is HeapOp.FieldAddress or HeapOp.StaticAddress or HeapOp.ElementAddress)
                        stack.Push(address);
                    else stack.Push(new(Read(address, site, frame)));
                    break;
                case HeapOp.NewArray: Pop(); stack.Push(new(Fresh(method, pc))); break;
                case HeapOp.ReserveObject: stack.Push(new(Fresh(method, pc))); break;
                case HeapOp.NewObject or HeapOp.InitializeObject:
                    int n = op.Parameters?.Length ?? 0;
                    budget.Charge(n);
                    var values = new ulong[n];
                    for (int i = n - 1; i >= 0; i--) values[i] = Pop().Points;
                    ulong receiver = op.Op == HeapOp.NewObject ? Fresh(method, pc) : Pop().Points;
                    foreach (var copy in op.Initializations ?? [])
                    {
                        budget.Charge();
                        Write(new(receiver, op.Type + "." + copy.Field), values[copy.Argument],
                            new(method.Method, copy.Site), frame);
                    }
                    stack.Push(new(receiver)); break;
                case HeapOp.Call or HeapOp.Recur:
                    var child = op.Op == HeapOp.Recur ? method : method.Calls[pc];
                    var activation = frames[child];
                    budget.Charge(child.Parameters.Length);
                    for (int i = child.Parameters.Length - 1; i >= 0; i--)
                        Include(ref activation.Slots[i], Pop().Points);
                    if (child.ResultType != "void") stack.Push(new(activation.Returns));
                    break;
                case HeapOp.Return:
                    if (body.Result != "void")
                    {
                        ulong result = Pop().Points;
                        Include(ref frame.Returns, result);
                        if (method == root && (result & ~Entry) != 0) Publications.Add(site);
                    }
                    if (stack.Count != 0) throw new Unsupported("Unexpected stack at return");
                    live = false;
                    break;
                default: throw new Unsupported($"Unsupported effect operation at {op.Site}");
            }
        }
        if (live) throw new Unsupported("Missing return or branch");
    }
}
