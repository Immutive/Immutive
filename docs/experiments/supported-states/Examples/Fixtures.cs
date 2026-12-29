namespace Supported;

public static class Fixtures
{
    public static readonly Example<Edit.Order, Edit.Change, Edit.SaveOrder> Edit = new(
        "Edit",
        Initial: new(4, 50, new(5, new(2, 10), new(1, 5))),
        Input: new(4, 1, 5),
        Expected: new(5, 50, new(5, new(2, 10), new(5, 5))),
        Effect: new(4, new(5, 50, new(5, new(2, 10), new(5, 5)))),
        Rejected:
        [
            (new(3, 1, 5), "stale revision"),
            (new(4, 2, 1), "invalid cell"),
            (new(4, 0, -1), "invalid cell"),
            (new(4, 0, 5), "order limit"),
            (new(4, 1, 6), "order limit")
        ],
        Decide: Supported.Edit.Decide);

    public static readonly Example<Device.Station, Device.Release, Device.Dispense> Device = new(
        "Device",
        Initial: new(8),
        Input: new(3, true),
        Expected: new(5),
        Effect: new(3),
        Rejected:
        [
            (new(3, false), "open guard"),
            (new(0, true), "invalid quantity"),
            (new(9, true), "invalid quantity")
        ],
        Decide: Supported.Device.Decide);

    public static readonly Example<Import.Totals, Import.Batch, Import.Append> Import = new(
        "Import",
        Initial: new(3, 10),
        Input: new(3, 4, 5, 6),
        Expected: new(6, 25),
        Effect: new(3, 15),
        Rejected:
        [
            (new(0, 4, 5, 6), "wrong offset"),
            (new(6, 4, 5, 6), "wrong offset"),
            (new(3, 4, -1, 6), "negative reading")
        ],
        Decide: Supported.Import.Decide);

    public static readonly Example<Report.Catalog, Report.Inputs, Report.Publish> Report = new(
        "Report",
        Initial: new(6),
        Input: new(new(7, 4, 4), new(7, 4, 2)),
        Expected: new(7),
        Effect: new(7, 2),
        Rejected:
        [
            (new(new(7, 4, 4), new(8, 4, 2)), "wrong revision"),
            (new(new(6, 4, 4), new(6, 4, 2)), "wrong revision"),
            (new(new(7, 4, 4), new(7, 3, 2)), "invalid summaries"),
            (new(new(7, 4, 5), new(7, 4, 2)), "invalid summaries"),
            (new(new(7, 4, 3), new(7, 4, 2)), "need source rows")
        ],
        Decide: Supported.Report.Decide);
}
