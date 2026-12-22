using Immutive.StructuralView;

namespace OrderFlow;

internal static class GridPlacement
{
    private sealed record Depot(string Code, InventoryGrid Dock, InventoryGrid[] Racks);
    private sealed record Network(Depot Local, Depot[] Depots);

    internal static void Run()
    {
        StructureGrid<InventoryGrid, int> bins = null!;
        var rack = StructureSchema.Define<InventoryGrid>("rack", b =>
            bins = b.GridValues<int[,], int>("Units", r => r.Units));
        StructureGroup<Depot, InventoryGrid> dock = null!;
        StructureRepeat<Depot, InventoryGrid> racks = null!;
        var depot = StructureSchema.Define<Depot>("depot", b =>
        {
            dock = b.Group("Dock", d => d.Dock, rack);
            racks = b.Repeat("Racks", d => d.Racks, rack);
        });
        StructureGroup<Network, Depot> local = null!;
        StructureRepeat<Network, Depot> depots = null!;
        var network = StructureSchema.Define<Network>("network", b =>
        {
            local = b.Group("Local", n => n.Local, depot);
            depots = b.Repeat("Depots", n => n.Depots, d => d.Code, depot);
        });
        var remote = depots.ByKey("B");

        // An already placed grid belongs to its original parent, including any element selectors.
        // 配置済みの配列は、要素の選択条件を含めて元の親に結び付いている。
        var receiving = bins.In(dock);
        var storage = bins.In(racks.ByIndex(0));
        Reject(() => receiving.In(local), "GroupOf(");
        Reject(() => receiving.In(remote), ".Group(");
        Reject(() => storage.In(local), ".Repeat(");
        Reject(() => storage.In(remote), ".Repeat(");

        // Reuse the declaration for each route, including a missing depot.
        // 元の宣言を使い、倉庫が見つからない場合も含めて経路を選び分ける。
        var localDock = bins.In(local.GroupOf(dock));
        var unit = bins.Cells.Element.GetField<int>();
        StructureSelection<Network> Quantity(StructureGrid<Network, int> grid) =>
            grid.Cells.ByCoordinate(0, 1).Get(unit);
        var selected = network.Select(localDock.Shape, Quantity(localDock),
            Quantity(bins.In(remote.Group(dock))),
            Quantity(bins.In(local.Repeat(racks).ByIndex(0))),
            Quantity(bins.In(remote.Repeat(racks).ByIndex(0))),
            Quantity(bins.In(depots.ByKey("unknown").Group(dock))));

        static InventoryGrid Stock(int count) => new(new int[,] { { 0, count } });
        var a = new Depot("A", Stock(1), [Stock(3)]);
        var b = new Depot("B", Stock(2), [Stock(4)]);
        var input = new Network(a, [a, b]);
        foreach (var view in new[] { selected, network.RestoreSelection(selected.SaveSelection()) })
        {
            if (view.Read(input).Values.ToArray() is not
                [{ Value: IReadOnlyList<(int, int)> and [(0, 1), (0, 2)] },
                 { Value: 1 }, { Value: 2 }, { Value: 3 }, { Value: 4 },
                 { SelectionIndex: 5, Status: StructureValueStatus.Missing }])
                throw new InvalidOperationException("Grid paths or cell selectors changed.");
        }
    }

    private static void Reject(Action place, string hint)
    {
        try { place(); }
        catch (ArgumentException e) when (e.Message.Contains(hint, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Expected a second In to suggest {hint}.");
    }
}
