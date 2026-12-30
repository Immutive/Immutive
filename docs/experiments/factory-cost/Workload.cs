namespace FactorySimulator;

internal static class Workload
{
    internal static Draft Create(int machines, int products)
    {
        if (machines is < 2 or > 1024 || machines % 2 != 0 || products is < 2 or > 128 || machines * products > 4096)
            throw new ArgumentOutOfRangeException();
        var items = Enumerable.Range(1, products)
            .Select(i => new ProductRow(i, i == 1 ? "A" : $"P{i}", $"Product {i}")).ToArray();
        var plant = Enumerable.Range(1, machines)
            .Select(i => new MachineRow(i, i % 2 == 1 ? 1 : 2, $"M{i}", 100m, 5m)).ToArray();
        var rates = plant.SelectMany(m => items.Select(p =>
            new RateRow(products * (m.Id - 1) + p.Id, m.Id, p.Code, m.StepId == 1 ? 100m : 110m)));
        return Factory.Sample() with { Products = [.. items], Machines = [.. plant], Rates = [.. rates] };
    }
}
