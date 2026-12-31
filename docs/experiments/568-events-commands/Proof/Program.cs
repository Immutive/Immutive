using System.Globalization;
using Trial;

namespace Proof;

internal static class Program
{
    private enum Result { Preserved, Initial, State, Command, Overflow, Mismatch, Vacuous, Inconclusive }

    private static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Check("increasing IDs", Rule.Increasing, Result.Preserved);
        Check("missing order guard", Rule.Increasing with { Guard = (s, e) => 0 < e.Id }, Result.Mismatch);
        var rule = Rule.Sequence;
        Check("sequence", rule, Result.Preserved);
        Check("invalid initial", rule with { Initial = -1 }, Result.Initial);
        Check("invalid next", rule with { Next = (s, e) => -1 }, Result.State);
        Check("off by one", rule with { Command = (s, e) => s.Id }, Result.Command);
        Check("unguarded increment", rule with { Guard = (s, e) => checked(s.Id + 1) == e.Id }, Result.Overflow);
        Check("command overflow", rule with { Command = (s, e) => checked(e.Id + 1) }, Result.Overflow);
        Check("valid but stale", rule with { Command = (s, e) => 1 }, Result.Mismatch);
        Check("reject all", rule with { Guard = (s, e) => s.Id < 0 }, Result.Vacuous);
        Check("unsupported call", rule with { Next = (s, e) => Math.Abs(e.Id) }, Result.Inconclusive);
        Check("unchecked wrap", rule with { Command = (s, e) => unchecked(s.Id + 1) }, Result.Inconclusive);
    }

    private static void Check(string name, Rule rule, Result expected)
    {
        Console.Write($"{name}: ");
        Result actual;
        try { actual = Verify(rule); }
        catch (NotSupportedException ex)
        {
            Console.Write($"{ex.Message}, ");
            actual = Result.Inconclusive;
        }
        Console.WriteLine(actual);
        if (actual != expected) throw new Exception($"Expected {expected}");
    }

    private static Result Verify(Rule rule)
    {
        string initial = Term.Integer(rule.Initial);
        string validInitial = Term.Valid(Issued.Rules, initial);
        if (Z3.Find($"(not {validInitial})") != null)
        {
            if (Issued.TryCreate(rule.Initial, out _, out _)) throw new Exception("Initial mismatch");
            Console.Write($"initial={rule.Initial}, factory replay: ");
            return Result.Initial;
        }

        var g = Term.Translate(rule.Guard);
        var n = Term.Translate(rule.Next);
        var c = Term.Translate(rule.Command);
        string inputs = $"(and {Term.Valid(Issued.Rules, "s")} {Term.Valid(Request.Rules, "e")})";
        string outputs = $"(and {n.D} {c.D} {Term.Valid(Issued.Rules, n.V)} {Term.Valid(Dispatch.Rules, c.V)})";
        string safe = $"(and {g.D} (=> {g.V} {outputs}))";
        var machine = rule.Compile();
        // Search for an input where expression evaluation or either raw candidate fails.
        if (Z3.Find($"(and {inputs} (not {safe}))") is { } bad)
            return Replay(machine, bad, invalid: true);

        // Satisfiability of a real first step is separate from inductive preservation.
        if (Z3.Find($"(and {inputs} (= s {initial}) {g.V})") is not { } first)
            return Result.Vacuous;

        // Separate requirement: advance and issue exactly the requested identifier.
        string matches = $"(and (< s e) (= {n.V} e) (= {c.V} e))";
        if (Z3.Find($"(and {inputs} {g.V} (not {matches}))") is { } mismatch)
        {
            Console.Write("ranges preserved, ");
            return Replay(machine, mismatch, invalid: false);
        }
        var step = machine.Step(machine.Initial, Request.Create(first.Event));
        if (!step.Accepted || step.State.Id != first.Event || step.Commands.Single().Id != first.Event)
            throw new Exception("First transition did not replay");
        Console.Write($"initial and preservation violations unsat, first request={first.Event}, ");
        return Result.Preserved;
    }

    private static Result Replay(Machine<Issued, Request, Dispatch> machine, Witness w, bool invalid)
    {
        Console.Write($"s={w.State}, e={w.Event}, C# replay: ");
        var state = Issued.Create(w.State);
        var request = Request.Create(w.Event);
        Step<Issued, Dispatch> step;
        try { step = machine.Step(state, request); }
        catch (OverflowException) when (invalid) { return Result.Overflow; }
        if (invalid && !step.Accepted && step.State == state && step.Commands.IsEmpty)
        {
            if (step.Error == "state") return Result.State;
            if (step.Error == "command") return Result.Command;
        }
        if (!invalid && step.Accepted &&
            (state.Id >= request.Id || step.State.Id != request.Id || step.Commands.Single().Id != request.Id))
            return Result.Mismatch;
        throw new Exception("Counterexample did not replay");
    }
}
