using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

internal sealed class Interpreter(Body body, Func<Instruction, Summary> resolve, Action<int> charge, bool trustClamp)
{
    // Pointers name slots in THIS frame. Aliased formal arguments name the same slot.
    private readonly record struct Item(Term Value, int? Address = null);

    private sealed class State
    {
        internal int Pc;
        internal Zone Region;
        internal readonly int[] Cells;
        internal readonly Term[] Slots;
        internal readonly List<Item> Stack;
        internal ImmutableStack<Access> Accesses;
        internal ImmutableStack<string> Trace;
        internal int Length;

        internal State(int[] cells, int locals)
        {
            Region = new(cells.Length);
            Cells = cells;
            Slots = new Term[cells.Length + locals];
            Array.Fill(Slots, Term.Constant(0));
            for (int i = 0; i < cells.Length; i++)
            {
                Slots[i] = new(i);
                if (cells[i] >= 0 && cells[i] != i)
                    Region = Region.Limit(new(i), new(cells[i]))!.Limit(new(cells[i]), new(i))!;
            }
            Stack = [];
            Accesses = ImmutableStack<Access>.Empty;
            Trace = ImmutableStack<string>.Empty;
        }

        internal State(State from, Zone region)
        {
            Pc = from.Pc;
            Region = region;
            Cells = from.Cells;
            Slots = [.. from.Slots];
            Stack = [.. from.Stack];
            Accesses = from.Accesses;
            Trace = from.Trace;
            Length = from.Length;
        }

        internal Item Pop()
        {
            if (Stack.Count == 0) throw new Unsupported("Stack underflow");
            var result = Stack[^1];
            Stack.RemoveAt(Stack.Count - 1);
            return result;
        }

        internal Term Number() => Pop() is { Address: null } item ? item.Value : throw new Unsupported("Expected integer");
        internal int Pointer() => Pop().Address ?? throw new Unsupported("Expected address");
        internal void Push(Term t) => Stack.Add(new(t));
        internal void Address(int slot) => Stack.Add(new(default, slot));
        internal void Access(int slot, bool write, string location)
        {
            if (slot < Cells.Length && Cells[slot] >= 0) Accesses = Accesses.Push(new(Cells[slot], write, location));
        }
    }

    private readonly Stack<State> pending = new();
    private readonly List<Exit> exits = [];

    internal Summary Run(bool il)
    {
        var dependencies = new HashSet<Dependency> { new(body.Key, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source) };
        int n = body.ByRef.Length;
        if (n > 16 || body.Locals > 256) throw new Unsupported("Frame limit");
        int[] cells = new int[n];
        void Partition(int i)
        {
            charge(1);
            if (i == n)
            {
                charge((n + 1) * (n + 1) + body.Locals);
                pending.Push(new State([.. cells], body.Locals));
                return;
            }
            if (body.ByRef[i])
                for (int j = 0; j < i; j++)
                    if (cells[j] == j) { cells[i] = j; Partition(i + 1); }
            cells[i] = body.ByRef[i] ? i : -1;
            Partition(i + 1);
        }
        Partition(0);
        while (pending.TryPop(out var s))
        {
            while (true)
            {
                charge(1);
                if ((uint)s.Pc >= body.Code.Length) throw new Unsupported("No return");
                var op = body.Code[s.Pc++];
                s.Trace = s.Trace.Push(op.Location);
                s.Length++;
                int k = op.Operand;
                switch (op.Code)
                {
                    case Op.Nop: break;
                    case Op.Constant: s.Push(Term.Constant(k)); break;
                    case Op.Argument:
                        if (s.Cells[k] >= 0) s.Address(s.Cells[k]);
                        else s.Push(s.Slots[k]);
                        break;
                    case Op.ArgumentAddress: s.Address(k); break;
                    case Op.StoreArgument: s.Slots[k] = s.Number(); break;
                    case Op.Local: s.Push(s.Slots[n + k]); break;
                    case Op.LocalAddress: s.Address(n + k); break;
                    case Op.StoreLocal: s.Slots[n + k] = s.Number(); break;
                    case Op.Read:
                        int from = s.Pointer();
                        s.Access(from, false, op.Location);
                        s.Push(s.Slots[from]);
                        break;
                    case Op.Write:
                        var value = s.Number();
                        int to = s.Pointer();
                        s.Access(to, true, op.Location);
                        s.Slots[to] = value;
                        break;
                    case Op.Dup:
                        var top = s.Pop();
                        s.Stack.Add(top);
                        s.Stack.Add(top);
                        break;
                    case Op.Pop: s.Pop(); break;
                    case Op.Branch: s.Pc = k; break;
                    case Op.IfTrue:
                    case Op.IfFalse:
                        var condition = s.Number();
                        var zero = Term.Constant(0);
                        int yes = op.Code == Op.IfTrue ? k : s.Pc;
                        int no = op.Code == Op.IfTrue ? s.Pc : k;
                        Fork(s, s.Region.Limit(condition, zero, -1), yes);
                        Fork(s, s.Region.Limit(zero, condition, -1), yes);
                        Fork(s, s.Region.Limit(condition, zero)?.Limit(zero, condition), no);
                        goto Finished;
                    case Op.Less:
                    case Op.Greater:
                    case Op.Equal:
                        var b = s.Number();
                        var a = s.Number();
                        if (op.Code == Op.Greater) (a, b) = (b, a);
                        bool equal = op.Code == Op.Equal;
                        Fork(s, s.Region.Limit(a, b, -1), s.Pc, equal ? 0 : 1);
                        if (equal)
                        {
                            Fork(s, s.Region.Limit(b, a, -1), s.Pc, 0);
                            Fork(s, s.Region.Limit(a, b)?.Limit(b, a), s.Pc, 1);
                        }
                        else Fork(s, s.Region.Limit(b, a), s.Pc, 0);
                        goto Finished;
                    case Op.Add: case Op.AddChecked: case Op.Sub: case Op.SubChecked:
                    case Op.Mul: case Op.MulChecked: case Op.Neg:
                        Arithmetic(s, op);
                        goto Finished;
                    case Op.Clamp:
                        if (!trustClamp) throw new Unsupported($"No trusted Math.Clamp contract at {op.Location}");
                        dependencies.Add(ClampContract.Evidence);
                        Clamp(s, op);
                        goto Finished;
                    case Op.Call:
                        var callee = resolve(op);
                        if (!callee.Complete) throw new Unsupported(callee.Reason!);
                        dependencies.UnionWith(callee.Dependencies);
                        Apply(s, callee);
                        goto Finished;
                    case Op.Return:
                        var result = s.Number();
                        if (s.Stack.Count != 0) throw new Unsupported("Nonempty stack");
                        Finish(s, result);
                        goto Finished;
                    default: throw new Unsupported($"Unsupported instruction at {op.Location}");
                }
            }
        Finished:;
        }
        return new(body, exits, dependencies);
    }

    private void Fork(State s, Zone? region, int pc, int? value = null)
    {
        if (region == null) return;
        var next = new State(s, region) { Pc = pc };
        if (value.HasValue) next.Push(Term.Constant(value.Value));
        pending.Push(next);
    }

    private void Finish(State s, Term? value)
    {
        var after = s.Cells.Select((slot, i) => slot < 0 ? new Term(i) : s.Slots[slot]);
        charge(s.Length);
        exits.Add(new(s.Region, s.Cells, value, after, s.Accesses.Reverse(), s.Trace.Reverse()));
    }

    private void Arithmetic(State s, Instruction op)
    {
        var b = s.Region.Fold(s.Number());
        var a = op.Code == Op.Neg ? Term.Constant(0) : s.Region.Fold(s.Number());
        bool check = op.Code is Op.AddChecked or Op.SubChecked or Op.MulChecked;
        bool add = op.Code is Op.Add or Op.AddChecked;
        bool multiply = op.Code is Op.Mul or Op.MulChecked;
        if ((add || multiply) && a.Parameter < 0) (a, b) = (b, a);
        if (a.Parameter < 0 && b.Parameter < 0)
        {
            long r = add ? a.Offset + b.Offset : multiply ? a.Offset * b.Offset : a.Offset - b.Offset;
            if (check && r is < int.MinValue or > int.MaxValue) Finish(s, null);
            else { s.Push(Term.Constant(unchecked((int)r))); pending.Push(s); }
            return;
        }
        if (multiply && b.Parameter < 0 && b.Offset is 0 or 1)
        {
            s.Push(b.Offset == 0 ? b : a);
            pending.Push(s);
            return;
        }
        if (!multiply && !add && a.Parameter == b.Parameter)
        {
            // The common variable cancels. Keep the mathematical result through the range test.
            a = new(-1, a.Offset - b.Offset);
            b = Term.Constant(0);
        }
        if (multiply || b.Parameter >= 0)
            throw new Unsupported($"Non-translation arithmetic at {op.Location}");
        Term sum = a.Shift(add ? b.Offset : -b.Offset);
        var lo = Term.Constant(int.MinValue);
        var hi = Term.Constant(int.MaxValue);
        Continue(s.Region.Limit(lo, sum)?.Limit(sum, hi), 0);
        Continue(s.Region.Limit(sum, lo, -1), 1L << 32);
        Continue(s.Region.Limit(hi, sum, -1), -(1L << 32));
        void Continue(Zone? region, long wrap)
        {
            if (region == null) return;
            var next = new State(s, region);
            if (check && wrap != 0) Finish(next, null);
            else { next.Push(sum.Shift(wrap)); pending.Push(next); }
        }
    }

    private void Clamp(State s, Instruction op)
    {
        var max = s.Number();
        var min = s.Number();
        var x = s.Number();
        // No model for ArgumentException. The caller must establish the precondition.
        if (s.Region.Limit(max, min, -1) != null)
            throw new Unsupported($"Math.Clamp might receive inverted bounds at {op.Location}");
        Enqueue(s.Region.Limit(x, min, -1), min);
        Enqueue(s.Region.Limit(min, x)?.Limit(x, max), x);
        Enqueue(s.Region.Limit(max, x, -1), max);
        void Enqueue(Zone? region, Term value)
        {
            if (region == null) return;
            var next = new State(s, region);
            next.Push(value);
            pending.Push(next);
        }
    }

    private void Apply(State s, Summary callee)
    {
        int n = callee.ByRef.Length;
        var args = new Term[n];
        var slots = new int[n];
        for (int i = n - 1; i >= 0; i--)
        {
            if (callee.ByRef[i])
            {
                slots[i] = s.Pointer();
                args[i] = s.Slots[slots[i]];
            }
            else args[i] = s.Number();
        }
        var cells = Summary.Canonical(callee.ByRef, slots);
        foreach (var e in callee.Exits)
        {
            charge(1);
            if (!e.Cells.SequenceEqual(cells) || s.Region.Intersect(e.Region, args) is not { } region) continue;
            charge(e.Trace.Length);
            var next = new State(s, region);
            foreach (var location in e.Trace) next.Trace = next.Trace.Push(location);
            next.Length += e.Trace.Length;
            foreach (var access in e.Accesses)
                next.Access(slots[access.Parameter], access.Write, access.Location);
            for (int i = 0; i < n; i++)
                if (cells[i] == i) next.Slots[slots[i]] = e.After[i].Substitute(args);
            if (e.ReturnValue is { } result)
            {
                next.Push(result.Substitute(args));
                pending.Push(next);
            }
            else Finish(next, null);
        }
    }
}
