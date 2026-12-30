extern alias original;
using Before = original::ConfigurationEditor.Budget;
using After = ConfigurationEditor.Budget;
using Immutive.Invariants;
using System.Text.Json;

string change = args.Single();
int[] standard = [0, -1, 1, 2, 64, 63, 65, int.MinValue, int.MaxValue];
int[] narrowed = [.. standard, 3, 62];
var fields = change == "fields" ? narrowed : standard;
foreach (int m in fields)
foreach (int c in change == "capacity" ? narrowed : standard)
foreach (int a in fields)
{
    string Expected(bool modified)
    {
        List<string> rules = [];
        bool strict = modified && change == "strict";
        bool outside(int x, string group) => modified && change == group
            ? x is < 2 or > 63 : x is < 1 or > 64;
        if (outside(m, "fields")) rules.Add("RangeAttribute/Minimum");
        if (outside(c, "capacity")) rules.Add("RangeAttribute/Capacity");
        if (outside(a, "fields")) rules.Add("RangeAttribute/Allocated");
        if (m > c || strict && m == c) rules.Add("Order/Minimum/Capacity");
        if (a > c || strict && a == c) rules.Add("Total/Allocated/Capacity");
        return string.Join(" ", rules);
    }

    string Check(bool changed, bool accepted, object? value, IReadOnlyList<Violation> errors)
    {
        var expected = Expected(changed);
        var actual = string.Join(" ", errors.Select(e => e.Code + "/" + string.Join("/", e.Members)));
        if (accepted != (value != null) || accepted != (expected == "") || expected != actual)
            throw new Exception($"{change} {changed} {m},{c},{a} expected {expected} got {actual}");
        return expected;
    }

    var old = Check(false, Before.TryCreate(m, c, a, out var b, out var x), b, x);
    var current = Check(true, After.TryCreate(m, c, a, out var n, out var y), n, y);
    Console.WriteLine(JsonSerializer.Serialize(new {m, c, a, old, current}));
}
