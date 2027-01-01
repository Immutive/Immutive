using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Exact c + Σ a[i] x[i] modulo 2^32. A complete result also establishes
/// normal termination and no external accesses under the shared execution assumptions.</summary>
public sealed class AffineSummary : ISemanticSummary
{
    public string Method { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public ImmutableArray<int> Coefficients { get; }
    public int Constant => Complete ? constant : throw new InvalidOperationException(Reason);
    private readonly int constant;
    public ImmutableArray<Dependency> Dependencies { get; }
    public ImmutableArray<string> Trace { get; }

    // An odd coefficient permutes all bit patterns with the other parameters fixed.
    // If every coefficient is even, all results have the parity of the constant.
    public Verdict CoversAllInt32 => !Complete ? Verdict.Unknown :
        Coefficients.Any(c => (c & 1) != 0) ? Verdict.Proved : Verdict.Refuted;

    /// <summary>A concrete unreachable output when coverage is refuted.</summary>
    public int? ExcludedValue => CoversAllInt32 == Verdict.Refuted ? Constant ^ 1 : null;

    internal AffineSummary(string method, string reason)
    {
        Method = method;
        Reason = reason;
        Coefficients = [];
        Trace = [];
        Dependencies = [];
    }

    private AffineSummary(string method, int[] value, HashSet<Dependency> dependencies, List<string> trace)
    {
        Method = method;
        Coefficients = [.. value.AsSpan(0, value.Length - 1)];
        constant = value[^1];
        Dependencies = [.. dependencies];
        Trace = [.. trace];
    }

    public int Evaluate(int[] inputs)
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        if (inputs.Length != Coefficients.Length) throw new ArgumentException("Wrong arity", nameof(inputs));
        int result = Constant;
        for (int i = 0; i < inputs.Length; i++)
            result = unchecked(result + Coefficients[i] * inputs[i]);
        return result;
    }

    public Finding Compare(AffineSummary other)
    {
        if (!Complete || !other.Complete || Coefficients.Length != other.Coefficients.Length)
            return new(Verdict.Unknown, Reason: Reason ?? other.Reason ?? "Different signatures");
        var inputs = new int[Coefficients.Length];
        if (Constant == other.Constant)
        {
            int i = 0;
            while (i < inputs.Length && Coefficients[i] == other.Coefficients[i]) i++;
            if (i == inputs.Length) return new(Verdict.Proved);
            inputs[i] = 1;
        }
        return new(Verdict.Refuted, new([.. inputs], [.. Enumerable.Repeat(-1, inputs.Length)]));
    }

    // Vectors carry the constant in their last slot. Stack values are immutable after publication.
    internal static AffineSummary Derive(Body body, bool il, Func<Instruction, AffineSummary> resolve, Action<int> charge)
    {
        int n = body.ByRef.Length;
        if (n > 16 || body.Locals > 256 || body.ByRef.Any(r => r))
            throw new Unsupported($"{body.Key}: expected a bounded frame with only value parameters");
        int[] Literal(int c)
        {
            var result = new int[n + 1];
            result[n] = c;
            return result;
        }
        static void Accumulate(int[] output, int[] input, int scale)
        {
            for (int i = 0; i < input.Length; i++) output[i] = unchecked(output[i] + scale * input[i]);
        }

        var arguments = new int[n][];
        for (int i = 0; i < n; i++)
        {
            arguments[i] = Literal(0);
            arguments[i][i] = 1;
        }
        var locals = new int[body.Locals][];
        Array.Fill(locals, Literal(0));
        var stack = new Stack<int[]>();
        var trace = new List<string>();
        var evidence = new HashSet<Dependency> { new(body.Key, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source) };
        int[] Pop() => stack.TryPop(out var value) ? value : throw new Unsupported("Stack underflow");
        for (int pc = 0; pc < body.Code.Length; pc++)
        {
            var op = body.Code[pc];
            charge(1);
            trace.Add(op.Location);
            switch (op.Code)
            {
                case Op.Nop: break;
                case Op.Branch when op.Operand > pc: // Debug IL may jump to a single return block.
                    pc = op.Operand - 1;
                    break;
                case Op.Constant: stack.Push(Literal(op.Operand)); break;
                case Op.Argument: stack.Push(arguments[op.Operand]); break;
                case Op.Local: stack.Push(locals[op.Operand]); break;
                case Op.StoreArgument: arguments[op.Operand] = Pop(); break;
                case Op.StoreLocal: locals[op.Operand] = Pop(); break;
                case Op.Dup:
                    var top = Pop();
                    stack.Push(top);
                    stack.Push(top);
                    break;
                case Op.Pop: Pop(); break;
                case Op.Neg:
                    var negative = Literal(0);
                    Accumulate(negative, Pop(), -1);
                    stack.Push(negative);
                    break;
                case Op.Sub: case Op.Add: case Op.Mul:
                    var right = Pop();
                    var left = Pop();
                    var result = Literal(0);
                    if (op.Code == Op.Mul)
                    {
                        if (right.AsSpan(0, n).ContainsAnyExcept(0)) (left, right) = (right, left);
                        if (right.AsSpan(0, n).ContainsAnyExcept(0))
                            throw new Unsupported($"Nonlinear product at {op.Location}");
                        Accumulate(result, left, right[n]);
                    }
                    else
                    {
                        Accumulate(result, left, 1);
                        Accumulate(result, right, op.Code == Op.Add ? 1 : -1);
                    }
                    stack.Push(result);
                    break;
                case Op.Call:
                    var callee = resolve(op);
                    if (!callee.Complete) throw new Unsupported(callee.Reason!);
                    charge(callee.Trace.Length);
                    evidence.UnionWith(callee.Dependencies);
                    trace.AddRange(callee.Trace);
                    var applied = Literal(callee.Constant);
                    for (int i = callee.Coefficients.Length - 1; i >= 0; i--)
                        Accumulate(applied, Pop(), callee.Coefficients[i]);
                    stack.Push(applied);
                    break;
                case Op.Return:
                    if (stack.Count != 1) throw new Unsupported($"Invalid return stack at {op.Location}");
                    return new(body.Key, Pop(), evidence, trace);
                default: throw new Unsupported($"{op.Location}: {op.Code} outside unchecked affine fragment");
            }
        }
        throw new Unsupported("Missing return");
    }
}
