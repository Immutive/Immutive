using FactorySimulator;

namespace FactoryTrial;

// Evidence can only be withheld. Even Full is forced to run the original
// whenever generation cannot derive a plan. Each editor owns one session.
internal enum Evidence { None, Immutable, Full, Exact }

internal sealed partial class Automatic(Evidence evidence = Evidence.Full)
{
    private Draft? previous;
    private Result? saved;
    internal int Hits { get; private set; }
    internal int Revalidations { get; private set; }

    internal Result Calculate(Draft input)
    {
        if (evidence == Evidence.None || Plan == "raw") return FactorySimulator.Factory.Calculate(input);
        if (previous != null && input != null && Reuse(input))
        {
            decimal? cost = Cost(input);
            Hits++;
            previous = input;
            // The original publishes new StepResult references AND a fresh array.
            // An IReadOnlyList result from a caller cannot be retained as trusted state.
            return saved! with { UnitCost = cost, Steps = Array.ConvertAll((StepResult[])saved!.Steps, static x => x with { }) };
        }

        var raw = FactorySimulator.Factory.Calculate(input!);
        saved = raw with { Steps = raw.Steps.ToArray() };
        previous = input;
        return raw;
    }
}

// Independent manual version. The design assumption is identical to Automatic:
// immutable rows, private single-entry snapshot, fresh reference results per call.
internal sealed class Manual(bool recheck = false, bool exact = false)
{
    private Draft? last;
    private Result? result;
    internal Result Calculate(Draft input)
    {
        if (input != null && last != null &&
            last.Lines == input.Lines && last.Steps == input.Steps &&
            last.Machines == input.Machines &&
            (last.Rates == input.Rates || exact && SameRates(last, input)) &&
            last.Breaks == input.Breaks && last.Shifts == input.Shifts &&
            input.Price >= 0 && input.Price <= 1_000_000 && decimal.Round(input.Price, 4) == input.Price &&
            (!recheck && last.Products == input.Products || FactorySimulator.Factory.Validate(input).Count == 0))
        {
            var old = result!;
            decimal? cost = old.Output == 0m ? null : old.Energy * input.Price / old.Output;
            var steps = (StepResult[])old.Steps;
            var fresh = new StepResult[steps.Length];
            for (int i = 0; i < steps.Length; i++) fresh[i] = steps[i] with { };
            last = input;
            return new(old.Minutes, old.Output, old.Energy, cost, fresh);
        }
        var current = FactorySimulator.Factory.Calculate(input!);
        result = current with { Steps = current.Steps.ToArray() };
        last = input;
        return current;
    }

    private static bool SameRates(Draft left, Draft right)
    {
        if (right.Rates.IsDefault || left.Rates.Length != right.Rates.Length) return false;
        Span<int> x = stackalloc int[4], y = stackalloc int[4];
        for (int i = 0; i < left.Rates.Length; i++)
        {
            var a = left.Rates[i];
            var b = right.Rates[i];
            if (b is null || a.Id != b.Id || a.MachineId != b.MachineId || a.Product != b.Product) return false;
            decimal.GetBits(a.Speed, x);
            decimal.GetBits(b.Speed, y);
            if (!x.SequenceEqual(y)) return false;
        }
        return true;
    }
}
