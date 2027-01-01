using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

// Enumerate alias partitions and acyclic paths, keeping symbolic guards.
// Never assume a guard is satisfiable just because its path was emitted.
internal sealed partial class WordInterpreter(Body body, Func<Instruction, WordSummary> resolve, Action<int> charge)
{
    private readonly int width = body.Kind is WordKind.Int32 or WordKind.UInt32 ? 32 : 64;
    private readonly List<WordNode> nodes = [];
    private readonly Dictionary<WordNode, int> interned = [];
    private readonly List<WordExit> exits = [];
    private readonly HashSet<Dependency> dependencies = [];
    private readonly Stack<Frame> pending = new();

    private int Intern(WordNode node)
    {
        if (interned.TryGetValue(node, out int known)) return known;
        charge(1);
        int index = nodes.Count;
        nodes.Add(node);
        interned.Add(node, index);
        return index;
    }

    private int Constant(int size, ulong value = 0) => Intern(new(WordOp.Constant, size, Bits: value));
    private int Input(int parameter) => Intern(new(WordOp.Input, width, Bits: (ulong)parameter));

    // The stack stores node indices or the one's complement of a slot number.
    private sealed class Frame(int[] cells, int[] slots)
    {
        internal readonly int[] Cells = cells;
        internal readonly int[] Slots = slots;
        internal int Pc;
        internal List<int> Stack = [];
        internal List<WordTest> Guard = [];
        internal List<Access> Accesses = [];
        internal List<string> Trace = [];
        internal int Cost => Slots.Length + Stack.Count + Guard.Count + Accesses.Count + Trace.Count + 1;

        internal int Pop()
        {
            if (Stack.Count == 0) throw new Unsupported("Stack underflow");
            int top = Stack[^1];
            Stack.RemoveAt(Stack.Count - 1);
            return top;
        }

        internal int Value()
        {
            int value = Pop();
            return value >= 0 ? value : throw new Unsupported("Expected a word");
        }

        internal int Address()
        {
            int address = Pop();
            return address < 0 ? ~address : throw new Unsupported("Expected an address");
        }

        internal void Access(int slot, bool write, string location)
        {
            if (slot < Cells.Length && Cells[slot] >= 0)
                Accesses.Add(new(Cells[slot], write, location));
        }
    }

    private Frame Fork(Frame s)
    {
        charge(s.Cost);
        return new(s.Cells, [.. s.Slots])
        {
            Pc = s.Pc, Stack = [.. s.Stack], Guard = [.. s.Guard],
            Accesses = [.. s.Accesses], Trace = [.. s.Trace]
        };
    }

    private void Finish(Frame s, int? result)
    {
        charge(s.Cost);
        if (transitions != null)
        {
            transitions.Add(new(result.HasValue ? Return : Overflow, [.. s.Guard], []));
            return;
        }
        var after = new int[s.Cells.Length];
        for (int i = 0; i < after.Length; i++)
            after[i] = s.Cells[i] < 0 ? Input(i) : s.Slots[s.Cells[i]];
        exits.Add(new([.. s.Cells], [.. s.Guard], result, [.. after], [.. s.Accesses], [.. s.Trace]));
    }

    internal WordSummary Run(bool il)
    {
        dependencies.Add(new(body.Key, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source));
        if (body.RequiredInitialization is { } required)
            dependencies.Add(new(required.TypeName + ".cctor", required.Version, EvidenceKind.AssumedInitialization));
        int n = body.ByRef.Length;
        if (n > 16 || body.Locals > 256) throw new Unsupported("Frame limit");
        var cells = new int[n];
        void Partition(int i)
        {
            charge(1);
            if (i == n)
            {
                charge(n + body.Locals);
                int[] slots = new int[n + body.Locals];
                for (int j = 0; j < n; j++) slots[j] = Input(cells[j] < 0 ? j : cells[j]);
                for (int j = 0; j < body.Locals; j++) slots[n + j] = Constant(LocalWidth(j));
                pending.Push(new([.. cells], slots));
                return;
            }
            if (body.ByRef[i])
                for (int j = 0; j < i; j++)
                    if (cells[j] == j) { cells[i] = j; Partition(i + 1); }
            cells[i] = body.ByRef[i] ? i : -1;
            Partition(i + 1);
        }
        Partition(0);
        while (pending.TryPop(out var s)) Walk(s);
        return new(body, nodes, exits, dependencies);
    }

    private int LocalWidth(int index) => body.BooleanLocals?[index] == true ? 32 : width;
    private int Expect(int node, int size) => nodes[node].Width == size ? node :
        throw new Unsupported("Mismatched stack width");

    private void Walk(Frame s)
    {
        int n = body.ByRef.Length;
        while (true)
        {
            charge(1);
            if ((uint)s.Pc >= body.Code.Length) throw new Unsupported("Missing return");
            var op = body.Code[s.Pc++];
            int k = op.Operand;
            s.Trace.Add(op.Location);
            switch (op.Code)
            {
                case Op.Nop: break;
                case Op.Constant: s.Stack.Add(Constant(32, unchecked((uint)k))); break;
                case Op.Constant64: s.Stack.Add(Constant(64, op.Bits)); break;
                case Op.Argument: s.Stack.Add(s.Cells[k] < 0 ? s.Slots[k] : ~s.Cells[k]); break;
                case Op.ArgumentAddress: s.Stack.Add(~k); break;
                case Op.StoreArgument: s.Slots[k] = Expect(s.Value(), width); break;
                case Op.Local: s.Stack.Add(s.Slots[n + k]); break;
                case Op.LocalAddress: s.Stack.Add(~(n + k)); break;
                case Op.StoreLocal:
                    int local = Expect(s.Value(), LocalWidth(k));
                    s.Slots[n + k] = body.BooleanLocals?[k] == true
                        ? Intern(new(WordOp.And, 32, local, Constant(32, 255))) : local;
                    break;
                case Op.Read or Op.Read64:
                    int from = s.Address();
                    s.Access(from, false, op.Location);
                    s.Stack.Add(Expect(s.Slots[from], op.Code == Op.Read ? 32 : 64));
                    break;
                case Op.Write or Op.Write64:
                    int value = Expect(s.Value(), op.Code == Op.Write ? 32 : 64);
                    int to = s.Address();
                    s.Access(to, true, op.Location);
                    s.Slots[to] = Expect(value, width);
                    break;
                case Op.Dup:
                    if (s.Stack.Count == 0) throw new Unsupported("Stack underflow");
                    s.Stack.Add(s.Stack[^1]);
                    break;
                case Op.Pop: s.Pop(); break;
                case Op.Branch or Op.IfTrue or Op.IfFalse:
                    if (op.Code == Op.Branch)
                    {
                        if (!Jump(s, op)) return;
                        break;
                    }
                    int condition = s.Value();
                    if (transitions != null && nodes[condition] is { Operation: WordOp.Constant } literal)
                    {
                        if ((literal.Bits != 0) == (op.Code == Op.IfTrue) && !Jump(s, op)) return;
                        break;
                    }
                    var taken = Fork(s);
                    taken.Guard.Add(new(condition, op.Code == Op.IfTrue));
                    if (Jump(taken, op)) pending.Push(taken);
                    s.Guard.Add(new(condition, op.Code == Op.IfFalse));
                    break;
                case Op.Not or Op.Neg:
                    int operand = s.Value();
                    int size = nodes[operand].Width;
                    s.Stack.Add(Intern(op.Code == Op.Not ? new(WordOp.Not, size, operand) :
                        new(WordOp.Subtract, size, Constant(size), operand)));
                    break;
                case Op.SignExtend or Op.ZeroExtend:
                    int arg = s.Value();
                    s.Stack.Add(nodes[arg].Width == 64 ? arg :
                        Intern(new(op.Code == Op.SignExtend ? WordOp.SignExtend : WordOp.ZeroExtend, 64, arg)));
                    break;
                case Op.Shl or Op.Shr or Op.ShrUnsigned:
                    int count = Expect(s.Value(), 32);
                    int input = s.Value();
                    int bits = nodes[input].Width;
                    bool Fits(int i) => nodes[i].Operation == WordOp.Constant && nodes[i].Bits < (ulong)bits;
                    var amount = nodes[count];
                    if (!Fits(count) && !(amount.Operation == WordOp.And && (Fits(amount.Left) || Fits(amount.Right))))
                        throw new Unsupported($"{op.Location}: shift count may exceed operand width");
                    var shift = op.Code == Op.Shl ? WordOp.ShiftLeft :
                        op.Code == Op.Shr ? WordOp.ShiftRightSigned : WordOp.ShiftRightUnsigned;
                    s.Stack.Add(Intern(new(shift, bits, input, count)));
                    break;
                case Op.Call: Compose(s, resolve(op)); return;
                case Op.Return:
                    int result = Expect(s.Value(), body.Predicate ? 32 : width);
                    if (s.Stack.Count != 0) throw new Unsupported("Unbalanced stack");
                    Finish(s, result);
                    return;
                default: Binary(s, op); break;
            }
        }
    }

    private void Binary(Frame s, Instruction op)
    {
        (WordOp code, WordOp? overflow) = op.Code switch
        {
            Op.Div => (WordOp.DivideSigned, null), Op.DivUnsigned => (WordOp.DivideUnsigned, null),
            Op.Rem => (WordOp.RemainderSigned, null), Op.RemUnsigned => (WordOp.RemainderUnsigned, null),
            Op.And => (WordOp.And, null), Op.Or => (WordOp.Or, null), Op.Xor => (WordOp.Xor, null),
            Op.Add => (WordOp.Add, null), Op.Sub => (WordOp.Subtract, null),
            Op.AddChecked => (WordOp.Add, (WordOp?)WordOp.AddOverflowSigned),
            Op.AddCheckedUnsigned => (WordOp.Add, WordOp.AddOverflowUnsigned),
            Op.SubChecked => (WordOp.Subtract, WordOp.SubtractOverflowSigned),
            Op.SubCheckedUnsigned => (WordOp.Subtract, WordOp.SubtractOverflowUnsigned),
            Op.Equal => (WordOp.Equal, null),
            Op.Less or Op.Greater => (WordOp.LessSigned, null),
            Op.LessUnsigned or Op.GreaterUnsigned => (WordOp.LessUnsigned, null),
            _ => throw new Unsupported($"{op.Location}: unsupported word instruction {op.Code}")
        };
        int right = s.Value();
        int left = Expect(s.Value(), nodes[right].Width);
        if (op.Code is Op.Div or Op.DivUnsigned or Op.Rem or Op.RemUnsigned)
            right = Divisor(right, op);
        if (op.Code is Op.Greater or Op.GreaterUnsigned) (left, right) = (right, left);
        if (overflow.HasValue)
        {
            int guard = Intern(new(overflow.Value, 32, left, right));
            s.Guard.Add(new(guard, true));
            Finish(s, null);
            s.Guard[^1] = new(guard, false);
        }
        int size = code is WordOp.Equal or WordOp.LessSigned or WordOp.LessUnsigned ? 32 : nodes[left].Width;
        s.Stack.Add(Intern(new(code, size, left, right)));
    }

    // Keep the signedness of the instruction. Allow a constant from a
    // local or a path, including ldc.i4 followed by conv.i8 / conv.u8.
    private int Divisor(int right, Instruction op)
    {
        var divisor = nodes[right];
        if (divisor.Operation is WordOp.SignExtend or WordOp.ZeroExtend &&
            nodes[divisor.Left] is { Operation: WordOp.Constant, Bits: var bits })
        {
            ulong value = divisor.Operation == WordOp.SignExtend ? unchecked((ulong)(long)(int)bits) : bits;
            right = Constant(64, value);
            divisor = nodes[right];
        }
        bool signed = op.Code is Op.Div or Op.Rem;
        if (divisor.Operation != WordOp.Constant || !BitOperations.IsPow2(divisor.Bits) ||
            (signed && (divisor.Bits >> (divisor.Width - 1)) != 0))
            throw new Unsupported($"{op.Location}: expected a positive power-of-two constant divisor");
        return right;
    }

    private void Compose(Frame s, WordSummary callee)
    {
        if (callee.RequiredInitialization != null) throw new Unsupported("Conditional callee");
        if (callee.Kind != body.Kind) throw new Unsupported("Word type changed");
        charge(callee.Dependencies.Length + callee.Nodes.Length + callee.Exits.Length);
        dependencies.UnionWith(callee.Dependencies);
        int n = callee.ByRef.Length;
        int[] slots = new int[n], args = new int[n];
        for (int i = n - 1; i >= 0; i--)
        {
            slots[i] = callee.ByRef[i] ? s.Address() : -1;
            args[i] = Expect(slots[i] < 0 ? s.Value() : s.Slots[slots[i]], width);
        }
        var aliases = Summary.Canonical(callee.ByRef, slots);
        // Substitute once using the pre-call store. No subsequent write can
        // change a node already bound to the caller's input or an earlier local.
        int[] map = new int[callee.Nodes.Length];
        for (int i = 0; i < map.Length; i++)
        {
            var node = callee.Nodes[i];
            map[i] = node.Operation == WordOp.Input ? args[(int)node.Bits] : Intern(node with
            {
                Left = node.Left < 0 ? -1 : map[node.Left],
                Right = node.Right < 0 ? -1 : map[node.Right]
            });
        }
        bool found = false;
        foreach (var e in callee.Exits)
        {
            if (!e.Cells.SequenceEqual(aliases)) continue;
            found = true;
            charge(e.Guard.Length + e.Trace.Length + e.Accesses.Length + n);
            var next = Fork(s);
            next.Trace.AddRange(e.Trace);
            foreach (var t in e.Guard) next.Guard.Add(new(map[t.Node], t.Nonzero));
            foreach (var a in e.Accesses) next.Access(slots[a.Parameter], a.Write, a.Location);
            for (int i = 0; i < n; i++)
                if (aliases[i] == i) next.Slots[slots[i]] = map[e.After[i]];
            if (e.Result is int result)
            {
                next.Stack.Add(map[result]);
                pending.Push(next);
            }
            else Finish(next, null);
        }
        if (!found) throw new Unsupported("Missing callee alias partition");
    }
}
