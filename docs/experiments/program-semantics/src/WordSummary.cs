using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

public enum WordOp
{
    Input, Constant, Add, Subtract, And, Or, Xor, Not, Equal, LessSigned, LessUnsigned,
    AddOverflowSigned, AddOverflowUnsigned, SubtractOverflowSigned, SubtractOverflowUnsigned,
    SignExtend, ZeroExtend,
    DivideSigned, DivideUnsigned, RemainderSigned, RemainderUnsigned,
    ShiftLeft, ShiftRightSigned, ShiftRightUnsigned
}

/// <summary>Operands index earlier nodes. Bits is an input ordinal or a constant's raw bits.
/// Comparisons and overflow predicates produce an I4 zero or one.
/// Division and remainder have a constant, positive power of two as Right.
/// Shift counts are 32-bit words in the range [0, Width).</summary>
public readonly record struct WordNode(WordOp Operation, int Width, int Left = -1, int Right = -1, ulong Bits = 0);

public readonly record struct WordTest(int Node, bool Nonzero);

/// <summary>A conditional exit, possibly infeasible. Result and After index Nodes.
/// Null Result denotes OverflowException. Equal reference cells require equal inputs.</summary>
public sealed record WordExit(ImmutableArray<int> Cells, ImmutableArray<WordTest> Guard, int? Result,
    ImmutableArray<int> After, ImmutableArray<Access> Accesses, ImmutableArray<string> Trace);

public sealed record WordSample<T>(T? ReturnValue, bool Overflow, ImmutableArray<T> After,
    ImmutableArray<Access> Accesses) where T : struct
{
    public TypeInitialization? RequiredInitialization { get; internal init; }
}

/// <summary>A caller obligation for the exact declaring type in the implementation snapshot.
/// Successful completion must precede entry in the actual runtime type instance.</summary>
public sealed record TypeInitialization(string AssemblyIdentity, string TypeName, string Version);

/// <summary>A total guarded relation when complete. Individual guards need not be satisfiable.</summary>
public sealed partial class WordSummary : ISemanticSummary
{
    public const string Assumptions = "Compiler-produced code, loadable types, fixed accessible bindings, " +
        "valid identical or byte-disjoint cells of the declared type, no interference, sufficient resources, " +
        "no instrumentation, interception or asynchronous faults.";
    public string ExecutionAssumptions => Assumptions;
    public string Method { get; }
    /// <summary>When present, all exits and witnesses are conditional on this unproved requirement.</summary>
    public TypeInitialization? RequiredInitialization { get; }
    public WordKind? Kind { get; }
    public ImmutableArray<bool> ByRef { get; } = [];
    public ImmutableArray<WordNode> Nodes { get; } = [];
    public ImmutableArray<WordExit> Exits { get; } = [];
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public string? Reason { get; }
    public bool Complete => Reason == null;
    internal bool PreferLowBits { get; }

    internal WordSummary(string method, string reason) => (Method, Reason) = (method, reason);

    internal WordSummary(Body body, List<WordNode> nodes, List<WordExit> exits, IEnumerable<Dependency> dependencies)
    {
        if (exits.Count == 0) throw new Unsupported("No exit");
        Method = body.Key;
        RequiredInitialization = body.RequiredInitialization;
        Kind = body.Kind;
        ByRef = [.. body.ByRef];
        Nodes = [.. nodes];
        foreach (var node in Nodes)
            if (node.Operation is WordOp.ShiftLeft or WordOp.ShiftRightSigned or WordOp.ShiftRightUnsigned &&
                LowSelector(node))
            {
                PreferLowBits = true;
                break;
            }
        Exits = [.. exits];
        Dependencies = [.. dependencies];
    }

    // Decide which end of the input to read first. A masked count
    // extracted by a constant right shift may be nearer the top.
    private bool LowSelector(WordNode shift)
    {
        var count = Nodes[shift.Right];
        if (count.Operation == WordOp.Constant) return false;
        // Look through the language's mask and one explicit mask.
        // Keep lookahead bounded even for a long shared expression.
        for (int i = 0; i < 2 && count.Operation == WordOp.And; i++)
        {
            if (Nodes[count.Left].Operation == WordOp.Constant) count = Nodes[count.Right];
            else if (Nodes[count.Right].Operation == WordOp.Constant) count = Nodes[count.Left];
            else break;
        }
        if (count.Operation is WordOp.ShiftRightSigned or WordOp.ShiftRightUnsigned &&
            Nodes[count.Right] is { Operation: WordOp.Constant, Bits: var start })
        {
            int length = shift.Width == 32 ? 5 : 6;
            return 2 * (int)start + length <= count.Width;
        }
        return true;
    }

    internal bool MatchesType<T>() => MatchesType<T>(Kind);

    internal static bool MatchesType<T>(WordKind? kind) => typeof(T) == (kind switch
    {
        WordKind.Int32 => typeof(int), WordKind.UInt32 => typeof(uint),
        WordKind.Int64 => typeof(long), WordKind.UInt64 => typeof(ulong), _ => null
    });

    /// <summary>Read this summary for typed arguments, without executing its subject.
    /// Supply a cell ID per parameter for multiple refs. Value parameter IDs are ignored.
    /// A sample preserves any initialization premise and cannot establish it.</summary>
    public WordSample<T> Evaluate<T>(T[] inputs, int[]? cells = null) where T : unmanaged, IBinaryInteger<T>
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        if (!MatchesType<T>()) throw new ArgumentException($"Expected {Kind} inputs", nameof(inputs));
        if (inputs.Length != ByRef.Length || (cells == null ? ByRef.Count(r => r) > 1 : cells.Length != inputs.Length))
            throw new ArgumentException("Supply entry values and explicit cell identities for multiple references.");
        var aliases = Summary.Canonical(ByRef, cells);
        for (int i = 0; i < inputs.Length; i++)
            if (aliases[i] >= 0 && inputs[i] != inputs[aliases[i]])
                throw new ArgumentException("One cell cannot have two initial values.");

        var values = new ulong[Nodes.Length];
        for (int i = 0; i < values.Length; i++)
        {
            var node = Nodes[i];
            ulong a = node.Left < 0 ? 0 : values[node.Left];
            ulong b = node.Right < 0 ? 0 : values[node.Right];
            bool narrow = node.Left >= 0 && Nodes[node.Left].Width == 32;
            ulong sign = narrow ? 1UL << 31 : 1UL << 63;
            ulong mask = node.Width == 32 ? uint.MaxValue : ulong.MaxValue;
            values[i] = mask & unchecked(node.Operation switch
            {
                WordOp.Input => ulong.CreateTruncating(inputs[(int)node.Bits]),
                WordOp.Constant => node.Bits,
                WordOp.Add => a + b,
                WordOp.Subtract => a - b,
                WordOp.DivideUnsigned => a / b,
                WordOp.RemainderUnsigned => a % b,
                WordOp.DivideSigned => (ulong)((narrow ? (int)a : (long)a) / (long)b),
                WordOp.RemainderSigned => (ulong)((narrow ? (int)a : (long)a) % (long)b),
                WordOp.ShiftLeft => a << (int)b,
                WordOp.ShiftRightSigned => (ulong)((narrow ? (int)a : (long)a) >> (int)b),
                WordOp.ShiftRightUnsigned => a >> (int)b,
                WordOp.And => a & b,
                WordOp.Or => a | b,
                WordOp.Xor => a ^ b,
                WordOp.Not => ~a,
                WordOp.Equal => a == b ? 1UL : 0,
                WordOp.LessSigned => (a ^ sign) < (b ^ sign) ? 1UL : 0,
                WordOp.LessUnsigned or WordOp.SubtractOverflowUnsigned => a < b ? 1UL : 0,
                WordOp.AddOverflowUnsigned => a > (narrow ? uint.MaxValue : ulong.MaxValue) - b ? 1UL : 0,
                WordOp.AddOverflowSigned => (~(a ^ b) & (a ^ (a + b)) & sign) != 0 ? 1UL : 0,
                WordOp.SubtractOverflowSigned => ((a ^ b) & (a ^ (a - b)) & sign) != 0 ? 1UL : 0,
                WordOp.SignExtend => (ulong)(long)(int)a,
                WordOp.ZeroExtend => a,
                _ => throw new InvalidOperationException()
            });
        }
        var exit = Exits.Single(e => e.Cells.SequenceEqual(aliases) &&
            e.Guard.All(t => (values[t.Node] != 0) == t.Nonzero));
        return new(exit.Result is int r ? T.CreateTruncating(values[r]) : null, exit.Result == null,
            [.. exit.After.Select(i => T.CreateTruncating(values[i]))], exit.Accesses)
            { RequiredInitialization = RequiredInitialization };
    }
}
