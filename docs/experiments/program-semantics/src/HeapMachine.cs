using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

// A location is either in one invocation's private frame or in the shared
// store. Address formation and value access are separate observable steps.
internal sealed partial class HeapMachine(HeapSummary subject, HeapState before,
    ImmutableArray<HeapValue> arguments, DecisionDiagram budget, HeapLocation? variable = null)
{
    private sealed record Address(HeapLocation Location, string Type, Slot?[]? Frame = null, int Index = 0);
    private sealed record Slot(HeapValue Value, ImmutableArray<HeapLocation> Data,
        Address? Pointer = null, int? Expression = null)
    {
        internal static Slot Number(int n) => new(HeapValue.Int(n), []);
        internal static Slot At(Address address) => new(default, [], address);
    }

    private sealed class Fault(string name) : Exception(name);
    private HeapState state = before;
    private readonly HeapState entry = before;
    private ImmutableDictionary<HeapLocation, Slot> writes = ImmutableDictionary<HeapLocation, Slot>.Empty;
    private readonly HashSet<HeapLocation> control = [];
    private readonly List<HeapAccess> effects = [];
    private bool captureTrace = true;
    private int accesses, firstRead = int.MaxValue, firstWrite = int.MaxValue;
    private readonly List<int> allocated = [];
    private string site = "";
    private bool External(int id) => id == 0 || entry.Types.ContainsKey(id);

    private Slot Input(HeapLocation location, HeapValue value) =>
        new(value, variable.HasValue ? [] : [location], Expression: location == variable ? 0 : null);

    private Slot Read(Address address)
    {
        if (address.Frame is { } frame) return Load(frame, address.Index);
        // Address formation already checked the receiver. In particular a
        // null fault can precede a read that needs a concrete scalar.
        if (address.Type == "double")
            throw new Unsupported($"{site}: Double value requires a numeric model");
        var place = address.Location;
        if (!writes.TryGetValue(place, out var result))
        {
            bool external = External(place.ObjectId);
            if (!state.Data.TryGetValue(place, out var value))
            {
                if (place.Kind != HeapLocationKind.Element && !state.Defaults.Contains(place.ObjectId))
                    throw new Unsupported($"{site}: missing input at {place}");
                value = HeapValue.Numeric(address.Type) ? HeapValue.Int(0) : HeapValue.Null;
            }
            Check(value, address.Type);
            result = external ? Input(place, value) : new Slot(value, []);
        }
        Record(place, false, result);
        return result;
    }

    private void Write(Address address, Slot value)
    {
        if (address.Frame is { } frame)
        {
            frame[address.Index] = value;
            return;
        }
        var place = address.Location;
        Check(value.Value, address.Type);
        if (state.Data.TryGetValue(place, out var old)) Check(old, address.Type);
        state = state.Set(place, value.Value);
        writes = writes.SetItem(place, value);
        Record(place, true, value);
    }

    private void Record(HeapLocation place, bool write, Slot value)
    {
        bool external = External(place.ObjectId);
        if (captureTrace) effects.Add(new(place, write, value.Value, external, site, value.Data));
        else if (external)
        {
            // An exit after k accesses includes a given kind exactly when
            // its first zero-based occurrence is strictly less than k.
            if (write) firstWrite = Math.Min(firstWrite, accesses);
            else firstRead = Math.Min(firstRead, accesses);
        }
        accesses++;
    }

    private void Guard(Slot slot)
    {
        if (variable.HasValue) return;
        budget.Charge(slot.Data.Length);
        control.UnionWith(slot.Data);
    }

    private void Check(HeapValue value, string type)
    {
        if (HeapValue.Numeric(type))
        {
            if (value.Fits(type)) return;
        }
        else if (!value.IsInteger && Compatible(value, type)) return;
        throw new Unsupported($"Expected {type}, got {value}");
    }

    // Only a complete chain ending at Object can establish incompatibility.
    // A missing class cannot justify either null from isinst or a cast fault.
    private bool Compatible(HeapValue value, string type)
    {
        if (value == HeapValue.Null) return true;
        string actual = state.Types.GetValueOrDefault(value.ObjectId)
            ?? throw new Unsupported("Missing runtime type");
        if (subject.Classes.GetValueOrDefault(actual)?.Abstract == true)
            throw new Unsupported($"Abstract runtime class {actual}");
        while (actual != type)
        {
            budget.Charge();
            if (!subject.Classes.TryGetValue(actual, out var known))
                throw new Unsupported($"Incomplete runtime hierarchy for {actual}");
            if (known.Parent == null) return false;
            actual = known.Parent;
        }
        return true;
    }

    private int Receiver(Slot receiver, string type)
    {
        Check(receiver.Value, type);
        Guard(receiver);
        if (receiver.Value == HeapValue.Null) throw new Fault(nameof(NullReferenceException));
        return receiver.Value.ObjectId;
    }

    private static Slot Load(Slot?[] frame, int i) =>
        frame[i] ?? throw new Unsupported("Uninitialized local");

    private Slot Allocate(string type)
    {
        int id = checked(state.LastId + 1);
        state = state.Fresh(id, type);
        allocated.Add(id);
        return new(HeapValue.Ref(id), []);
    }

    private sealed class Divergence(int start) : Exception
    {
        internal int Start => start;
    }

    // Frame slots are mutable. Freeze only the actual values, including all
    // reference identities. No interior pointers may cross a self-tail edge.
    private readonly record struct Invocation(ImmutableArray<HeapValue> Values)
    {
        public bool Equals(Invocation other) => Values.AsSpan().SequenceEqual(other.Values.AsSpan());
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in Values) hash.Add(value);
            return hash.ToHashCode();
        }
    }

    // A repeated payload proves divergence. The same value may reach a
    // later guard through a different argument. Close the provenance cycle
    // before publishing control dependencies, retaining one effect period.
    private readonly record struct Origins(ImmutableArray<(int, HeapLocation)> Items)
    {
        public bool Equals(Origins other) => Items.AsSpan().SequenceEqual(other.Items.AsSpan());
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var item in Items) hash.Add(item);
            return hash.ToHashCode();
        }
    }

    private Slot? Call(HeapSummary method, Slot?[] args)
    {
        if (!method.Recursive) return Frame(method, args, out _);
        var visited = new Dictionary<Invocation, int>();
        var snapshot = state;
        var origins = new HashSet<Origins>();
        Invocation? cycle = null;
        int periodEnd = 0;
        while (true)
        {
            budget.Charge(args.Length + 1);
            // Every heap write and allocation replaces the immutable state.
            // A changed store invalidates the entire set of previous entries.
            if (!ReferenceEquals(snapshot, state))
            {
                visited.Clear();
                snapshot = state;
            }
            if (variable.HasValue && args.Any(a => a!.Expression.HasValue))
                throw new Unsupported("Symbolic recursive argument");
            var key = new Invocation([.. args.Select(a => a!.Value)]);
            if (!visited.TryAdd(key, effects.Count) && cycle == null)
            {
                // Earlier symbolic checks could have thrown on some inputs.
                // The finite-exit query cannot represent a divergent remainder.
                if (variable.HasValue) throw new Unsupported("Recursive symbolic cycle");
                cycle = key;
                periodEnd = effects.Count;
            }
            if (cycle == key)
            {
                var items = ImmutableArray.CreateBuilder<(int, HeapLocation)>();
                for (int i = 0; i < args.Length; i++)
                {
                    var data = args[i]!.Data;
                    budget.Charge(data.Length);
                    foreach (var item in data) items.Add((i, item));
                }
                if (!origins.Add(new(items.ToImmutable())))
                {
                    effects.RemoveRange(periodEnd, effects.Count - periodEnd);
                    throw new Divergence(visited[key]);
                }
            }
            var value = Frame(method, args, out var next);
            if (next == null) return value;
            args = next;
        }
    }

    private Slot? Frame(HeapSummary method, Slot?[] args, out Slot?[]? next)
    {
        next = null;
        var body = method.Body!;
        budget.Charge(body.Locals + 1);
        var locals = new Slot?[body.Locals];
        var stack = new Stack<Slot>();
        Slot Pop() => stack.TryPop(out var x) ? x : throw new Unsupported("Stack underflow");
        Address Pointer() => Pop().Pointer ?? throw new Unsupported("Expected managed address");
        for (int pc = 0; pc < body.Code.Length; pc++)
        {
            budget.Charge();
            var step = body.Code[pc];
            site = step.Site;
            int k = step.Index;
            switch (step.Op)
            {
                case HeapOp.Nop: break;
                case HeapOp.Branch: pc = k - 1; break;
                case HeapOp.CastClass or HeapOp.IsInstance:
                    var operand = Pop();
                    if (operand.Pointer != null || operand.Value.IsInteger)
                        throw new Unsupported($"{site}: expected an object reference");
                    if (step.Op == HeapOp.CastClass) Guard(operand);
                    if (Compatible(operand.Value, step.Type!)) stack.Push(operand);
                    else if (step.Op == HeapOp.IsInstance) stack.Push(new(HeapValue.Null, operand.Data));
                    else throw new Fault(nameof(InvalidCastException));
                    break;
                case HeapOp.Not:
                    var unary = Pop();
                    if (unary.Expression.HasValue || !unary.Value.IsInteger)
                        throw new Unsupported($"{site}: expected a concrete Int32 for complement");
                    stack.Push(new(HeapValue.Int(~unary.Value.Integer), unary.Data));
                    break;
                case HeapOp.Equal or HeapOp.Less or HeapOp.Greater or HeapOp.Shr or HeapOp.ShrMasked
                    or HeapOp.And or HeapOp.Or or HeapOp.Xor or HeapOp.GreaterUnsigned:
                    var y = Pop();
                    var x = Pop();
                    stack.Push(Concrete(x, y, step.Op));
                    break;
                case HeapOp.Switch:
                    var selector = Pop();
                    if (selector.Expression.HasValue || selector.Pointer != null || !selector.Value.IsInteger)
                        throw new Unsupported($"{site}: expected a concrete Int32 for switch");
                    Guard(selector);
                    var table = step.Targets!;
                    int choice = selector.Value.Integer;
                    if ((uint)choice < (uint)table.Length) pc = table[choice] - 1;
                    break;
                case HeapOp.BranchTrue or HeapOp.BranchFalse:
                    var test = Pop();
                    if (test.Expression.HasValue || test.Pointer != null)
                        throw new Unsupported($"{site}: symbolic or managed pointer branch");
                    Guard(test);
                    bool truth = test.Value.IsInteger ? test.Value.Integer != 0 : test.Value != HeapValue.Null;
                    if (truth == (step.Op == HeapOp.BranchTrue)) pc = k - 1;
                    break;
                case HeapOp.Constant: stack.Push(Slot.Number(k)); break;
                case HeapOp.Null: stack.Push(new(HeapValue.Null, [])); break;
                case HeapOp.Local: stack.Push(Load(locals, k)); break;
                case HeapOp.Argument: stack.Push(Load(args, k)); break;
                case HeapOp.StoreLocal: locals[k] = Pop(); break;
                case HeapOp.StoreArgument: args[k] = Pop(); break;
                case HeapOp.LocalAddress: stack.Push(Slot.At(new(default, "", locals, k))); break;
                case HeapOp.ArgumentAddress: stack.Push(Slot.At(new(default, "", args, k))); break;
                case HeapOp.Dup: stack.Push(stack.Peek()); break;
                case HeapOp.Pop: Pop(); break;
                case HeapOp.Read: stack.Push(Read(Pointer())); break;
                case HeapOp.Write:
                    var saved = Pop();
                    Write(Pointer(), saved);
                    break;
                case HeapOp.Field or HeapOp.FieldAddress or HeapOp.StoreField:
                case HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic:
                case HeapOp.Element or HeapOp.ElementAddress or HeapOp.StoreElement:
                    var stored = step.Op is HeapOp.StoreField or HeapOp.StoreStatic or HeapOp.StoreElement ? Pop() : null;
                    Address address;
                    if (step.Op is HeapOp.Static or HeapOp.StaticAddress or HeapOp.StoreStatic)
                        address = new(HeapLocation.Static(step.Name!), step.Type!);
                    else if (step.Op is HeapOp.Field or HeapOp.FieldAddress or HeapOp.StoreField)
                    {
                        int dot = step.Name!.LastIndexOf('.');
                        int owner = Receiver(Pop(), step.Name[..dot]);
                        // Physical storage depends on the declaring type, not
                        // the static type of the expression used to reach it.
                        string field = state.Types[owner] == step.Name[..dot] ? step.Name[(dot + 1)..] : step.Name;
                        address = new(HeapLocation.Field(owner, field), step.Type!);
                    }
                    else
                    {
                        var index = Pop();
                        int owner = Receiver(Pop(), "int[]");
                        int offset = Fixed(index);
                        if (!variable.HasValue)
                        {
                            if (External(owner)) control.Add(HeapLocation.Length(owner));
                            else Guard(writes[HeapLocation.Length(owner)]);
                        }
                        if ((uint)offset >= state.Length(owner)) throw new Fault(nameof(IndexOutOfRangeException));
                        address = new(HeapLocation.Element(owner, offset), "int");
                    }
                    if (stored != null) Write(address, stored);
                    else stack.Push(step.Op is HeapOp.ElementAddress or HeapOp.FieldAddress or HeapOp.StaticAddress
                        ? Slot.At(address) : Read(address));
                    break;
                case HeapOp.Length:
                    int array = Receiver(Pop(), "int[]");
                    stack.Push(Read(new(HeapLocation.Length(array), "int")));
                    break;
                case HeapOp.ReserveObject:
                    stack.Push(Allocate(step.Type!));
                    break;
                case HeapOp.NewObject or HeapOp.InitializeObject:
                {
                    var types = step.Parameters ?? [];
                    budget.Charge(types.Length);
                    var values = types.Length == 0 ? Array.Empty<Slot>() : new Slot[types.Length];
                    for (int i = types.Length - 1; i >= 0; i--)
                    {
                        var argument = Pop();
                        if (argument.Pointer != null) throw new Unsupported($"{site}: managed constructor argument");
                        Check(argument.Value, types[i]);
                        values[i] = argument;
                    }
                    // IL newobj allocates here. Source already reserved its
                    // receiver before evaluating any argument.
                    var receiver = step.Op == HeapOp.NewObject ? Allocate(step.Type!) : Pop();
                    int owner = Receiver(receiver, step.Type!);
                    foreach (var copy in step.Initializations ?? [])
                    {
                        budget.Charge();
                        site = copy.Site;
                        Write(new(HeapLocation.Field(owner, copy.Field), copy.Type), values[copy.Argument]);
                    }
                    stack.Push(receiver);
                    break;
                }
                case HeapOp.NewArray:
                    int id = checked(state.LastId + 1);
                    var length = Pop();
                    int n = Fixed(length);
                    if (n < 0) throw new Fault(nameof(OverflowException));
                    if (n > Array.MaxLength) throw new Unsupported("Array size outside resource model");
                    state = state.ZeroArray(id, n);
                    writes = writes.Add(HeapLocation.Length(id), length);
                    allocated.Add(id);
                    stack.Push(new(HeapValue.Ref(id), []));
                    break;
                case HeapOp.Add or HeapOp.AddChecked or HeapOp.Sub or HeapOp.SubChecked:
                    var right = Pop();
                    stack.Push(Arithmetic(Pop(), right, step.Op));
                    break;
                case HeapOp.Call or HeapOp.Recur:
                    var child = step.Op == HeapOp.Recur ? method : method.Calls[pc];
                    budget.Charge(child.Parameters.Length);
                    var actual = new Slot?[child.Parameters.Length];
                    for (int i = actual.Length - 1; i >= 0; i--) actual[i] = Pop();
                    // The receiver is evaluated first. The check belongs
                    // here, after every argument, including on a tail edge.
                    if (step.Dispatch == HeapDispatch.Checked)
                        Receiver(actual[0]!, child.Parameters[0]);
                    else if (step.Dispatch == HeapDispatch.Direct)
                    {
                        Check(actual[0]!.Value, child.Parameters[0]);
                        if (actual[0]!.Value == HeapValue.Null)
                            throw new Unsupported("Direct IL call on a null receiver");
                    }
                    if (step.Op == HeapOp.Recur)
                    {
                        if (stack.Count != 0) throw new Unsupported("Nonempty tail-call stack");
                        next = actual;
                        return null;
                    }
                    if (Call(child, actual) is { } value) stack.Push(value);
                    break;
                case HeapOp.Return:
                    var result = body.Result == "void" ? null : Pop();
                    if (stack.Count != 0 || result?.Pointer != null) throw new Unsupported("Invalid return stack");
                    if (result != null) Check(result.Value, body.Result);
                    return result;
                default: throw new Unsupported($"{site}: unsupported heap operation");
            }
        }
        throw new Unsupported("Missing return");
    }

    private int Fixed(Slot slot)
    {
        if (slot.Expression.HasValue) throw new Unsupported($"{site}: symbolic array shape or index");
        Guard(slot);
        return slot.Value.Integer;
    }

    private Slot Concrete(Slot a, Slot b, HeapOp op)
    {
        if (a.Expression.HasValue || b.Expression.HasValue || a.Pointer != null || b.Pointer != null)
            throw new Unsupported($"{site}: symbolic or managed pointer operand");
        // For object references cgt.un is used for comparison to null.
        // Never order two non-null identities by their model numbers.
        if (op == HeapOp.GreaterUnsigned && !a.Value.IsInteger && b.Value == HeapValue.Null)
        {
            budget.Charge(a.Data.Length + b.Data.Length);
            return new(HeapValue.Int(a.Value == HeapValue.Null ? 0 : 1), OriginsOf(a, b));
        }
        if (op != HeapOp.Equal && (!a.Value.IsInteger || !b.Value.IsInteger))
            throw new Unsupported($"{site}: expected signed Int32 operands");
        // C# masks the count. ECMA-335 (Partition III, shr) leaves out-of-range shr unspecified.
        int value = op switch
        {
            HeapOp.And => a.Value.Integer & b.Value.Integer,
            HeapOp.Or => a.Value.Integer | b.Value.Integer,
            HeapOp.Xor => a.Value.Integer ^ b.Value.Integer,
            HeapOp.GreaterUnsigned => unchecked((uint)a.Value.Integer) > unchecked((uint)b.Value.Integer) ? 1 : 0,
            HeapOp.Equal => a.Value == b.Value ? 1 : 0,
            HeapOp.Less => a.Value.Integer < b.Value.Integer ? 1 : 0,
            HeapOp.Greater => a.Value.Integer > b.Value.Integer ? 1 : 0,
            HeapOp.Shr when (uint)b.Value.Integer >= 32 => throw new Unsupported($"{site}: unspecified shr count"),
            HeapOp.Shr or HeapOp.ShrMasked => a.Value.Integer >> b.Value.Integer,
            _ => throw new Unsupported($"{site}: unsupported concrete operation")
        };
        budget.Charge(a.Data.Length + b.Data.Length);
        return new(HeapValue.Int(value), OriginsOf(a, b));
    }

    private static ImmutableArray<HeapLocation> OriginsOf(Slot a, Slot b) =>
        a.Data.IsEmpty ? b.Data : b.Data.IsEmpty ? a.Data : [.. a.Data.Union(b.Data)];

    private Slot Arithmetic(Slot a, Slot b, HeapOp op)
    {
        bool add = op is HeapOp.Add or HeapOp.AddChecked;
        bool check = op is HeapOp.AddChecked or HeapOp.SubChecked;
        long right = b.Value.Integer;
        long result = a.Value.Integer + (add ? right : -right);
        if (check) { Guard(a); Guard(b); }
        int? expression = null;
        if (a.Expression.HasValue || b.Expression.HasValue)
            expression = Symbolic(a, b, add, check);
        else if (check && result is < int.MinValue or > int.MaxValue)
            throw new Fault(nameof(OverflowException));
        budget.Charge(a.Data.Length + b.Data.Length);
        return new(HeapValue.Int(unchecked((int)result)), OriginsOf(a, b), Expression: expression);
    }

    private (Slot? Result, string? Error) Apply()
    {
        budget.Charge();
        if (!subject.Complete) throw new Unsupported(subject.Reason!);
        if (arguments.Length != subject.Parameters.Length) throw new Unsupported("Wrong argument count");
        var args = new Slot?[arguments.Length];
        for (int i = 0; i < args.Length; i++)
        {
            if (subject.Parameters[i] == "ref int") throw new Unsupported("Bind ref int in a caller");
            Check(arguments[i], subject.Parameters[i]);
            args[i] = Input(HeapLocation.Argument(i), arguments[i]);
        }
        try
        {
            if (subject.IsInstance)
            {
                site = subject.Method;
                int id = Receiver(args[0]!, subject.Parameters[0]);
                if (subject.RuntimeReceiverType is { } exact && state.Types[id] != exact)
                    throw new Unsupported($"Expected runtime receiver {exact}");
            }
            return (Call(subject, args), null);
        }
        catch (Fault error) { return (null, error.Message); }
    }

    internal HeapResult Evaluate()
    {
        try
        {
            var (result, error) = Apply();
            var escape = Escape(result?.Value);
            budget.Charge(0);
            return new(subject, entry, arguments, effects, control, allocated, after: state, result: result?.Value,
                exception: error, faultSite: error == null ? null : site, data: result?.Data ?? [], escaped: escape);
        }
        catch (Divergence cycle)
        {
            return new(subject, entry, arguments, effects, control, allocated, cycleStart: cycle.Start);
        }
        catch (Exception e) when (e is Unsupported or OverflowException)
        {
            return new(subject, entry, arguments, effects, control, allocated, reason: e.Message);
        }
    }

    // A fresh id cannot occur in the entry heap. Only surviving reference
    // writes and the outermost return can add edges to fresh objects.
    private ImmutableArray<int> Escape(HeapValue? result)
    {
        if (allocated.Count == 0) return [];
        var edges = new Dictionary<int, List<int>>();
        var pending = new Stack<int>();
        var seen = new HashSet<int>();
        if (result is { IsInteger: false } root && !External(root.ObjectId)) pending.Push(root.ObjectId);
        foreach (var (place, slot) in writes)
        {
            budget.Charge();
            if (slot.Value.IsInteger || External(slot.Value.ObjectId)) continue;
            if (External(place.ObjectId)) pending.Push(slot.Value.ObjectId);
            else
            {
                if (!edges.TryGetValue(place.ObjectId, out var list)) edges.Add(place.ObjectId, list = []);
                list.Add(slot.Value.ObjectId);
            }
        }
        while (pending.TryPop(out int id))
        {
            budget.Charge();
            if (seen.Add(id) && edges.TryGetValue(id, out var children))
                foreach (int child in children) pending.Push(child);
        }
        return [.. allocated.Where(seen.Contains)];
    }
}
