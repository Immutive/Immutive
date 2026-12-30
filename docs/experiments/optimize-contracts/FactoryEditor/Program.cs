using FactorySimulator;
using FactoryTrial;

Cell price = new("", 0, "Price"), speed = new("Rates", 1, "Speed");
var plan = new Automatic();
var original = new Preview(Factory.Calculate);
var automatic = new Preview(plan.Calculate);
var manual = new Preview(new Manual().Calculate);
Preview[] sessions = [original, automatic, manual];
foreach (var (field, text) in new[] { (price, "40"), (price, "40.05"), (speed, "120"),
    (price, "bad"), (price, "-1"), (price, "30"), (speed, "0"), (speed, "100") })
{
    foreach (var s in sessions) s.Set(field, text);
    Verify(sessions);
}
foreach (var s in sessions) s.Transfer(back: true);
Verify(sessions);
foreach (var s in sessions) s.Transfer(back: false);
Verify(sessions);
Console.WriteLine($"PASS editor plan={Automatic.Plan} intercepted={automatic.Calls} hits={plan.Hits}");
if (Automatic.Plan == "raw" || automatic.Calls != 11) throw new Exception("Missed Editor call sites");

var identity = new Automatic();
var exactPlan = new Automatic(Evidence.Exact);
Preview[] live = [new(Factory.Calculate), new(identity.Calculate), new(exactPlan.Calculate), new(new Manual(exact: true).Calculate)];
Trace("start", _ => { });
Trace("price40", e => e.Set(price, "40"));
Trace("speed120", e => e.Set(speed, "120"));
Trace("price45", e => e.Set(price, "45"));
Trace("speed120.00", e => e.Set(speed, "120.00"));
Trace("invalid", e => e.Set(price, "invalid"));
Trace("price50", e => e.Set(price, "50"));
Trace("undo", e => e.Transfer(back: true));
Trace("redo", e => e.Transfer(back: false));

void Trace(string name, Action<Preview> edit)
{
    int before = identity.Hits, exactBefore = exactPlan.Hits;
    foreach (var e in live) edit(e);
    Verify(live);
    var model = live[0].Model;
    var p = model.Preview;
    Console.WriteLine(FormattableString.Invariant(
        $"STEP,{name},{model.Read(price)},{model.Read(speed)},{(model.Held ? 1 : 0)},{p.Output},{p.Energy},{p.UnitCost},{identity.Hits-before},{exactPlan.Hits-exactBefore}"));
}

Run("editor-price", [(price, "40"), (price, "30")]);
(Cell, string)[] mixed = [(price, "31"), (price, "32"), (price, "33"), (speed, "120"),
                      (price, "34"), (price, "35"), (price, "30"), (speed, "100")];
Run("editor-mixed", mixed);
Run("editor-mixed-exact", mixed, exact: true);
Run("editor-speed", [(speed, "120"), (speed, "100")]);

void Verify(Preview[] all)
{
    var a = all[0].Model;
    foreach (var s in all)
    {
        var b = s.Model;
        if (a.Revision != b.Revision || a.Held != b.Held || a.CanUndo != b.CanUndo || a.CanRedo != b.CanRedo ||
            a.Read(price) != b.Read(price) || a.Read(speed) != b.Read(speed) ||
            !a.Problems.SequenceEqual(b.Problems) || !a.Pending.SequenceEqual(b.Pending) ||
            a.Preview.Minutes != b.Preview.Minutes || !a.Preview.Steps.SequenceEqual(b.Preview.Steps) ||
            !a.Preview.Steps.Zip(b.Preview.Steps).All(t => Bits(t.First.Capacity, t.Second.Capacity)) ||
            !Bits(a.Preview.Output, b.Preview.Output) || !Bits(a.Preview.Energy, b.Preview.Energy) ||
            !Bits(a.Preview.UnitCost, b.Preview.UnitCost))
            throw new Exception("Changed editor behavior");
    }
}

static bool Bits(decimal? a, decimal? b) =>
    a.HasValue == b.HasValue && decimal.GetBits(a ?? 0).SequenceEqual(decimal.GetBits(b ?? 0));

void Run(string name, (Cell Cell, string Text)[] edits, bool exact = false)
{
    var candidate = new Automatic(exact ? Evidence.Exact : Evidence.Full);
    var plain = new Preview(Factory.Calculate);
    var auto = new Preview(candidate.Calculate);
    var hand = new Preview(new Manual(exact: exact).Calculate);
    long Apply(Preview view, int index)
    {
        var (cell, text) = edits[index % edits.Length];
        view.Set(cell, text);
        var p = view.Model.Preview;
        return p.UnitCost.GetHashCode() ^ p.Output.GetHashCode() ^ p.Energy.GetHashCode();
    }
    int rebuilt = 0;
    for (int i = 0; i < 32; i++)
    {
        var before = auto.Model.Valid;
        var expected = Apply(plain, i);
        if (expected != Apply(auto, i) || expected != Apply(hand, i))
            throw new Exception("Edited values differ");
        var after = auto.Model.Valid;
        if (edits[i % edits.Length].Cell == price && before.Rates != after.Rates &&
            before.Rates.SequenceEqual(after.Rates)) rebuilt++;
    }
    Console.WriteLine($"EDITOR {name} edits={auto.Model.Revision} hits={candidate.Hits} revalidations={candidate.Revalidations} equal-rates-new-array-on-price={rebuilt}");
    if (auto.Model.Revision != 32 || auto.Calls != 33) throw new Exception("A timed edit would be a no-op");
    if (exact && candidate.Hits != 24) throw new Exception("Expected all 24 price-only edits to hit");
    if (args.Contains("--check")) return;
    Measure.Run(name, 512, i => Apply(plain, i), i => Apply(auto, i), i => Apply(hand, i));
    if (auto.Model.Revision != 32 + 8 * 512) throw new Exception("Edit was skipped");
}

namespace FactoryTrial
{
    // Only the two Factory.Calculate calls in Editor.cs are intercepted. All three
    // arms pay the same dispatch cost. Scope the route to one synchronous operation.
    internal sealed class Preview
    {
        [ThreadStatic] private static Preview? current;
        private readonly Func<Draft, Result> calculate;
        internal int Calls { get; private set; }
        internal Editor Model { get; }

        internal Preview(Func<Draft, Result> handler)
        {
            calculate = handler;
            var previous = current;
            current = this;
            try { Model = new Editor(Factory.Sample()); }
            finally { current = previous; }
        }

        internal static Result Route(Draft valid)
        {
            if (current is not { } session) return Factory.Calculate(valid);
            session.Calls++;
            return session.calculate(valid);
        }

        internal void Set(Cell field, string text)
        {
            var previous = current;
            current = this;
            try { Model.Set(field, text); }
            finally { current = previous; }
        }

        internal void Transfer(bool back)
        {
            var previous = current;
            current = this;
            try { if (!(back ? Model.Undo() : Model.Redo())) throw new Exception("No history"); }
            finally { current = previous; }
        }
    }
}
