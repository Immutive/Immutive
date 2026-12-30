using FactorySimulator;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        // The two overlapping breaks total 1,441 minutes. The application maps the repair
        // to the early start and the overlap, suppressing the generic break-total messages.
        var multiple = Factory.Sample() with
        {
            Shifts = [new(7, 1, 1440)],
            Breaks = [new(9, 7, 0, 720), new(10, 7, 719, 1440)]
        };
        static Draft Correct(Draft input) => input with
        {
            Breaks = input.Breaks.SetItem(0, input.Breaks[0] with { Start = 1, End = 719 })
        };
        var valid = Correct(multiple);
        var single = valid with { Shifts = [new(7, -1, 1440)] };
        if (OperatingWindow.TryCreate(1, 1440, 1441, out _, out var rules) ||
            rules is not [{ Code: "RangeAttribute", Members: ["BreakMinutes"] },
                          { Code: "BreakTotal", Members: ["Start", "End", "BreakMinutes"] }])
            throw new InvalidOperationException("Wrong operating window diagnostics");

        static int Check(Draft input, int expected)
        {
            var issues = Factory.Validate(input);
            bool matched = expected switch
            {
                0 => issues.Count == 0,
                1 => issues is [{ Table: "Shifts", Id: 7, Field: "Start" }],
                4 => issues is [{ Table: "Breaks", Id: 9, Field: "Start" },
                                { Table: "Shifts", Id: 7, Field: "Start" },
                                { Table: "Breaks", Id: 9, Field: "End" },
                                { Table: "Breaks", Id: 10, Field: "Start" }],
                _ => false
            };
            if (!matched) throw new InvalidOperationException("Wrong shift or break repair targets");
            return issues.Count;
        }

        Measure.Case("factory-valid", 1024, () => Check(valid, 0));
        Measure.Case("factory-single", 1024, () => Check(single, 1));
        Measure.Case("factory-multiple", 1024, () => Check(multiple, 4));
        Measure.Case("factory-repair", 512, () => Check(multiple, 4) + Check(Correct(multiple), 0));
    }
}
