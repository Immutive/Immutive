using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

/// <summary>Storage is identified by its declaring class, including hidden fields.</summary>
public readonly record struct HeapField(string DeclaringType, string Name);

/// <summary>An entry value followed by zero or more field selections. Different
/// paths may identify the same value or storage. An instance receiver is argument zero.
/// Compare Argument and the field sequence for syntactic equality.</summary>
public sealed class HeapPath
{
    public int Argument { get; }
    public ImmutableList<HeapField> Fields { get; }

    internal HeapPath(int argument, ImmutableList<HeapField> fields) => (Argument, Fields) = (argument, fields);
}

/// <summary>One successful read when the execution reaches and passes its checks.</summary>
public readonly record struct HeapRead(HeapPath Path, string Method, string Site);

/// <summary>A necessary condition for proceeding. A null TargetType requires a
/// non-null value. Otherwise null and instances assignable to TargetType pass.
/// Evaluate in order. Only the first failure determines the exceptional exit.</summary>
public readonly record struct HeapReadCondition(HeapPath Path, string Method, string Site,
    int ReadsBefore, string? TargetType)
{
    public string Exception => TargetType == null ? nameof(NullReferenceException) : nameof(InvalidCastException);
}

/// <summary>Exact read-only relation on valid typed heaps under the subject's
/// hypotheses, including any runtime receiver restriction. The state is unchanged
/// on every exit. No claim that a particular exit or entry is reachable.</summary>
public sealed class HeapReadSummary : ISemanticSummary
{
    public HeapSummary Subject { get; }
    public string Method => Subject.Method;
    public HeapModel Model => Subject.Model;
    public string ExecutionAssumptions => Subject.ExecutionAssumptions;
    public TypeInitialization? RequiredInitialization => Subject.RequiredInitialization;
    public ImmutableArray<TypeInitialization> RequiredInitializations => Subject.RequiredInitializations;
    public ImmutableArray<Dependency> Dependencies => Subject.Dependencies;
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }

    private readonly HeapPath? result;
    private readonly ImmutableArray<HeapRead> reads;
    private readonly ImmutableArray<HeapReadCondition> checks;

    /// <summary>Source of the returned value if all conditions pass.
    /// A double path does not specify the bit representation of a NaN.</summary>
    public HeapPath ReturnPath => result ?? throw new InvalidOperationException(Reason);
    /// <summary>Ordered reads on normal return. On a fault take only the
    /// prefix of length ReadsBefore on the first failing condition.</summary>
    public ImmutableArray<HeapRead> Reads => Complete ? reads : throw new InvalidOperationException(Reason);
    /// <summary>Jointly necessary and sufficient for normal return, in execution order.</summary>
    public ImmutableArray<HeapReadCondition> Conditions => Complete ? checks : throw new InvalidOperationException(Reason);

    internal HeapReadSummary(HeapSummary subject, AnalysisOptions options, CancellationToken token)
    {
        Subject = subject;
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (!subject.Complete) throw new Unsupported(subject.Reason!);
            var builder = new Paths(budget);
            var path = builder.Entry(subject);
            budget.Charge(builder.Reads.Count + builder.Checks.Count);
            reads = [.. builder.Reads];
            checks = [.. builder.Checks];
            budget.Charge(0);
            result = path;
        }
        catch (Exception e) when (e is Unsupported or OverflowException) { Reason = e.Message; }
        Work = budget.Work;
    }

    // During a successful prefix every live value denotes an entry path.
    // Calls substitute paths for formals, so guards and reads from callees
    // interleave with argument evaluation at their actual execution points.
    private sealed class Paths(AnalysisBudget budget)
    {
        internal readonly List<HeapRead> Reads = [];
        internal readonly List<HeapReadCondition> Checks = [];
        private readonly HashSet<HeapPath> nonNull = new(ReferenceEqualityComparer.Instance);

        private void Check(HeapPath path, string method, string site, string? target = null)
        {
            // Reuse a fact only for the very same symbolic value. Two roots
            // with different names are never assumed to denote disjoint heaps.
            if (target != null || nonNull.Add(path))
                Checks.Add(new(path, method, site, Reads.Count, target));
        }

        internal HeapPath Entry(HeapSummary subject)
        {
            budget.Charge(subject.Parameters.Length);
            var args = new HeapPath[subject.Parameters.Length];
            for (int i = 0; i < args.Length; i++) args[i] = new(i, []);
            if (subject.IsInstance) Check(args[0], subject.Method, subject.Method);
            return Apply(subject, args);
        }

        private HeapPath Apply(HeapSummary method, HeapPath[] args)
        {
            var body = method.Body!;
            budget.Charge(body.Locals + 1);
            if (body.Result == "void" || body.Parameters.Contains("ref int"))
                throw new Unsupported($"{method.Method}: expected a value result and by-value arguments");
            var locals = new HeapPath?[body.Locals];
            var stack = new Stack<HeapPath>();
            HeapPath Pop() => stack.TryPop(out var path) ? path : throw new Unsupported("Missing read path");
            for (int pc = 0; pc < body.Code.Length; pc++)
            {
                budget.Charge();
                var step = body.Code[pc];
                int k = step.Index;
                switch (step.Op)
                {
                    case HeapOp.Nop: break;
                    case HeapOp.Branch when k > pc: pc = k - 1; break;
                    case HeapOp.Argument: stack.Push(args[k]); break;
                    case HeapOp.Local:
                        stack.Push(locals[k] ?? throw new Unsupported($"{step.Site}: no local read path"));
                        break;
                    case HeapOp.StoreLocal: locals[k] = Pop(); break;
                    case HeapOp.Dup:
                        var copy = Pop();
                        stack.Push(copy);
                        stack.Push(copy);
                        break;
                    case HeapOp.Pop: Pop(); break;
                    case HeapOp.Field:
                        var owner = Pop();
                        Check(owner, method.Method, step.Site);
                        int dot = step.Name!.LastIndexOf('.');
                        var field = new HeapField(step.Name[..dot], step.Name[(dot + 1)..]);
                        // Share prefixes in the balanced immutable list. A flat
                        // copy per read would make a long chain quadratic.
                        budget.Charge(1 + BitOperations.Log2((uint)owner.Fields.Count + 1));
                        var read = new HeapPath(owner.Argument, owner.Fields.Add(field));
                        Reads.Add(new(read, method.Method, step.Site));
                        stack.Push(read);
                        break;
                    case HeapOp.CastClass:
                        var operand = Pop();
                        Check(operand, method.Method, step.Site, step.Type!);
                        stack.Push(operand);
                        break;
                    case HeapOp.Call:
                        var child = method.Calls[pc];
                        budget.Charge(child.Parameters.Length);
                        var actual = new HeapPath[child.Parameters.Length];
                        for (int i = actual.Length - 1; i >= 0; i--) actual[i] = Pop();
                        if (step.Dispatch == HeapDispatch.Checked)
                            Check(actual[0], method.Method, step.Site);
                        else if (step.Dispatch == HeapDispatch.Direct && !nonNull.Contains(actual[0]))
                            throw new Unsupported($"{step.Site}: possibly null direct receiver");
                        stack.Push(Apply(child, actual));
                        break;
                    case HeapOp.Return when stack.Count == 1: return Pop();
                    default: throw new Unsupported($"{step.Site}: no read path for {step.Op}");
                }
            }
            throw new Unsupported($"{method.Method}: missing read path return");
        }
    }
}

public sealed partial class HeapSummary
{
    /// <summary>Derive return, ordered field reads and failure conditions without
    /// supplying a heap. Supports straight-line projections and their composition.</summary>
    public HeapReadSummary AnalyzeReadPaths(AnalysisOptions? options = null, CancellationToken token = default) =>
        new(this, options ?? Options, token);
}
