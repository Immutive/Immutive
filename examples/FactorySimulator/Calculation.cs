namespace FactorySimulator;

public sealed record StepResult(int StepId, decimal Capacity, bool Bottleneck);
public sealed record Result(int Minutes, decimal Output, decimal Energy, decimal? UnitCost, IReadOnlyList<StepResult> Steps);

public sealed partial record Factory
{
    // Educational steady-state model: parallel capacities add; serial steps take the minimum.
    // Every operating machine consumes its stated power, including spare capacity at non-bottlenecks.
    public static Result Calculate(Draft valid)
    {
        var factory = Build(valid);
        int minutes = factory.Shifts.Sum(shift => shift.Window.End - shift.Window.Start - shift.Window.BreakMinutes);
        decimal output = 0m, energy = 0m;
        var results = new Dictionary<int, StepResult>();
        foreach (var line in factory.Lines)
        {
            var capacities = line.Steps.Select(step => (step.Step.Id,
                Capacity: step.Machines.Sum(machine => machine.Rates[line.Line.Product].Speed * machine.Machine.Uptime / 100m))).ToArray();
            decimal limiting = capacities.Min(step => step.Capacity);
            output += limiting * minutes;
            foreach (var step in capacities) results.Add(step.Id, new(step.Id, step.Capacity, step.Capacity == limiting));
            energy += line.Steps.SelectMany(step => step.Machines).Sum(machine => machine.Machine.Power * machine.Machine.Uptime / 100m) * minutes / 60m;
        }
        return new(minutes, output, energy, output == 0m ? null : energy * factory.Price / output,
            valid.Steps.Select(step => results[step.Id]).ToArray());
    }
}
