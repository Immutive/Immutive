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
    return command == 0 ? Decision.Reject("zero") : Decision.Accept(old + command);
}
var machine = new Transition<int, int>(0, Decide, i => i is >= 0 and <= 3);
Throws<ArgumentException>(() => new Transition<int, int>(-1, Decide, i => i >= 0));
Throws<ArgumentNullException>(() => new Transition<int, int>(0, null!));
Throws<ArgumentException>(() => Decision.Reject(" "));
Throws<InvalidOperationException>(() => { Decision<int> invalid = default(Decision.Rejection); });
Throws<InvalidOperationException>(() => { Decision<int, int> invalid = default(Decision.Rejection); });
var names = new Transition<string, bool>("initial", (s, change) => change ? Decision.Accept("next") : Decision.Reject("stay"));
Check(names.Step("initial", true) is { Accepted: true, State: "next" } &&
      names.Step("initial", false) is { Accepted: false, State: "initial", Error: "stay" }, "String state or rejection");
Throws<InvalidOperationException>(() => new Transition<int, int>(0, (_, _) => default).Step(0, 1));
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
Throws<ArgumentNullException>(() => new Transition<int, string>(0, (_, _) => default).Step(0, null!));
var order = new Order(new Line(2));
var change = new Transition<Order, int, string>(order,
    (s, count) => count == 0 ? Decision.Reject("required")
        : Decision.Accept(s with { Line = new(count) }, "write"),
    s => s.Line.Count > 0);
foreach (int count in new[] { -1, 0 })
{
    var result = change.Step(order, count);
    Check(!result.Accepted && ReferenceEquals(result.State, order), "Rejection lost original");
    Check(result.Commands.IsEmpty, "Command on rejection");
}

var updated = change.Step(order, 5);
Check(updated.Accepted && updated.Commands is ["write"] && updated.State.Line.Count == 5 &&
    change.Initial.Line.Count == 2 && ReferenceEquals(order, change.Initial), "Mutated source");
Throws<ArgumentNullException>(() => change.Step(null!, 1));
Throws<ArgumentNullException>(() => Decision.Accept<Order, int>(null!, 1));
Throws<ArgumentNullException>(() => Decision.Accept<Order, string>(order, null!));
Throws<InvalidOperationException>(() => new Transition<int, int, int>(0, (_, _) => default).Step(0, 0));
var zero = new Transition<int, int, int>(1, (_, _) => Decision.Accept(0, 0)).Step(1, 1);
Check(zero.Accepted && zero.State == 0 && zero.Commands is [0], "Valid zero rejected");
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
        return input == 0 ? Decision.Reject("zero") : Decision.Accept(state + input);
    }
}
