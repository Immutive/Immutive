using Immutive.StateMachines;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

HistoryChecks.Run();
Throws<ArgumentOutOfRangeException>(() => new History<int>(0, -1));
Throws<ArgumentNullException>(() => new History<string>(null!, 1));
var edits = new History<string>("a", 2).Record("b").Record("c");
Throws<ArgumentNullException>(() => edits.Record(null!));
foreach (var delta in new[] { int.MinValue, -2, 0, 2, int.MaxValue })
    Check(edits.Move(delta) == null, "Invalid moves must not skip an entry");
var previous = edits.Move(-1)!;
Check(previous.Move(1)!.Current == "c" && previous.Record("d").Move(1) == null &&
    edits.Current == "c" && edits.Revision == 2, "A discarded proposal lost the original history");

var first = new Line(1);
var equal = new Line(1);
var recorded = new History<Line>(first, 1).Record(equal);
var back = recorded.Move(-1)!;
var fork = back.Record(new Line(2));
Check(ReferenceEquals(recorded.Current, equal) && ReferenceEquals(back.Current, first) &&
    ReferenceEquals(back.Move(1)!.Current, equal) && !fork.CanRedo && fork.Current.Count == 2,
    "An equal edit must keep both original references across a fork");

int calls = 0;
Decision<int> Decide(int old, int command)
{
    calls++;
    return command == 0 ? Decision<int>.Reject("zero") : Decision<int>.Accept(old + command);
}
var machine = new StateMachine<int, int>(0, Decide, i => i is >= 0 and <= 3);
Throws<ArgumentException>(() => new StateMachine<int, int>(-1, Decide, i => i >= 0));
Throws<ArgumentNullException>(() => new StateMachine<int, int>(0, null!));
Throws<ArgumentException>(() => Decision<int>.Reject(" "));
Throws<InvalidOperationException>(() => new StateMachine<int, int>(0, (_, _) => default).Step(0, 1));
Throws<InvalidOperationException>(() => _ = default(StepResult<int>).State);
for (int state = -1; state <= 4; state++)
for (int delta = -4; delta <= 4; delta++)
{
    calls = 0;
    var result = machine.Step(state, delta);
    bool valid = state >= 0 && state <= 3;
    string? expected = !valid ? "Invalid source state." : delta == 0 ? "zero" :
        state + delta < 0 || state + delta > 3 ? "Invalid target state." : null;
    Check(result.Accepted == (expected == null) && result.Error == expected, "Wrong decision");
    Check(result.State == (expected == null ? state + delta : state), "Wrong state");
    Check(calls == (valid ? 1 : 0), "Unexpected calculation");
    var value = new RangeRule(3).Step(state, delta);
    Check((value.Accepted, value.State, value.Error) == (result.Accepted, result.State, result.Error),
        "Value rule differs from the delegate");
}

Throws<InvalidOperationException>(() => new RangeRule(3).Step(0, int.MinValue));
Throws<ArgumentNullException>(() => new StateMachine<int, string>(0, (_, _) => default).Step(0, null!));
var order = new Order(new Line(2));
var change = new StateMachine<Order, int, string>(order,
    (s, count) => count == 0 ? Decision<Order, string>.Reject("required")
        : Decision<Order, string>.Accept(s with { Line = new(count) }, "write"),
    s => s.Line.Count > 0);
foreach (int count in new[] { -1, 0 })
{
    var result = change.Step(order, count);
    Check(!result.Accepted && ReferenceEquals(result.State, order), "Rejection lost original");
    Throws<InvalidOperationException>(() => _ = result.Effect);
}

var updated = change.Step(order, 5);
Check(updated.Accepted && updated.Effect == "write" && updated.State.Line.Count == 5 &&
    change.Initial.Line.Count == 2 && ReferenceEquals(order, change.Initial), "Mutated source");
Throws<ArgumentNullException>(() => change.Step(null!, 1));
Throws<ArgumentNullException>(() => Decision<Order, int>.Accept(null!, 1));
Throws<ArgumentNullException>(() => Decision<Order, string>.Accept(order, null!));
Throws<InvalidOperationException>(() => new StateMachine<int, int, int>(0, (_, _) => default).Step(0, 0));
var zero = new StateMachine<int, int, int>(1, (_, _) => Decision<int, int>.Accept(0, 0)).Step(1, 1);
Check(zero.Accepted && zero.State == 0 && zero.Effect == 0, "Valid zero rejected");
Console.WriteLine("Local contracts passed (54 state/input pairs, immutable records and invalid decisions).");

sealed record Line(int Count);
sealed record Order(Line Line);

readonly struct RangeRule(int maximum) : ITransitionRule<int, int>
{
    public bool IsValid(int state) => state >= 0 && state <= maximum;

    public Decision<int> Decide(int state, int input)
    {
        if (!IsValid(state)) throw new Exception("An invalid source reached the value rule");
        if (input == int.MinValue) return default;
        return input == 0 ? Decision<int>.Reject("zero") : Decision<int>.Accept(state + input);
    }
}
