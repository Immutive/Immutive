"""ConfigurationEditor experiment. The cut before the queue scan is application-specific."""
from pathlib import Path
import re
import sys

stage = Path(sys.argv[1]).resolve()
mode = sys.argv[2]
if (not (stage / ".trial-536").is_file() or (stage / ".git").exists()
        or mode not in ("narrow", "wide", "rules")):
    raise ValueError("Expected a trial copy and narrow/wide mode")
app = stage / "examples/ConfigurationEditor"
file = app / "DraftRules.cs"
if stage not in file.resolve().parents or file.is_symlink():
    raise ValueError("Expected a direct staged file")
source = file.read_text()
model = (app / "Model.cs").read_text()

# This adapter needs the reviewed row-validation semantics, in particular:
# positive contributions and no cross-row constraint on the name.
for anchor in ("if (!Settings.ValidName(name))", "if (slots is < 1 or > 64)",
               "sum += slots;", "public const int MaxRows = 32;",
               "if (ValidCapacity && slots > capacity)"):
    if model.count(anchor) != 1:
        raise ValueError("Reassess queue dependencies and sum bounds")

budget = model.split("public sealed partial record Budget", 1)[1].split("\n}", 1)[0]
ranges = {field: (low, high) for low, high, field in
          re.findall(r"\[Range\((-?\d+), (-?\d+)\)\] public int (\w+) ", budget)}
rules = re.findall(r"\[Invariant\(nameof\((\w+)\), nameof\((\w+)\), [^\]]+\)\]\s+"
                   r"private static bool (\w+)\(int (\w+), int (\w+)\) => (\w+) <= (\w+);", budget)
if (set(ranges) != {"Minimum", "Capacity", "Allocated"} or len(rules) != 2
        or budget.count("[Invariant(") != 2 or budget.count("[Range(") != 3
        or {(a, b) for a, b, *_ in rules} != {("Minimum", "Capacity"), ("Allocated", "Capacity")}
        or any((x, y) != (lhs, rhs) for _, _, _, x, y, lhs, rhs in rules)):
    raise ValueError("Reassess Budget proof")

# Require exact agreement with the generated input mask, including rule identity.
def expected_mask(field):
    columns = [(name,) for name in ranges] + [(a, b) for a, b, *_ in rules]
    return sum(1 << i for i, args in enumerate(columns) if field in args)


# The Invariants generator requires exactly one syntax declaration per model.
# Clone only the reviewed closed predicate expressions into the adapter.
# Numeric range endpoints are taken from the same int declarations.
def direct(field):
    low, high = ranges[field]
    checks = [f"({field} >= {low} && {field} <= {high})"]
    checks += [f"{name}({a}, {b})" for a, b, name, *_ in rules if field in (a, b)]
    return f"""    private static bool Check{field}Change(int Minimum, int Capacity, int Allocated)
        => {" & ".join(checks)};"""

helper = '''
    // The key is the live draft. Only a successful, complete pass authorizes a shortcut.
    // No field, draft model, returned list or translated text is retained by this adapter.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Last> prior = new();
    private sealed class Last
    {
        internal ImpactPoint Point;
        internal bool Accepted;
        internal int Rows;
        internal int Total;

        internal bool Reuse(ImpactPoint now, EditField<int> minimum, DraftStructureEditing.Fields1 pool)
        {
            if (!Accepted || now.ChangeSince(Point) is not { } path) return false;
            if (!global::Probe.Rules.Affected(path) &&
                (path == "" || path == "Queues.Name" && Settings.ValidName(now.Text)))
                return Hit(now, 0);
            // WIDE
            return false;
        }

        private bool Hit(ImpactPoint now, int touched)
        {
            Point = now;
            global::Probe.Impact.Count("configuration.skip");
            global::Probe.Impact.Count("configuration.totals-skipped");
            global::Probe.Impact.Count("configuration.factories-skipped");
            global::Probe.Impact.Count("configuration.rows-skipped", Rows);
            global::Probe.Impact.Count("configuration.rules-skipped", 5 - touched);
            global::Probe.Impact.Count("configuration.rules-direct", touched);
            return true;
        }
    }
'''
if mode == "rules":
    # Apply the attribute only to the private compiler input, never the checked-in model.
    marker = "[Immutable, GenerateInvariantFactory]"
    if model.count(marker) != 1: raise ValueError("Expected one Budget")
    (app / "Model.cs").write_text(model.replace(marker,"[Immutable, GenerateInvariantFactory(GenerateRules = true)]"))
    helper = helper.replace("// WIDE", Path(__file__).with_name("individual.cs").read_text().strip("\n"))
if mode == "wide":
    # With <= 32 contributions in [1,64], the previous valid sum cannot wrap.
    # Every single contribution <= sum. If the new Total rule passes, so do
    # all per-row capacity checks. On rejection, restore full diagnostic order.
    helper = helper.replace("// WIDE", '''
            if (path is not ("Pool.Minimum" or "Pool.Capacity")) return false;
            int expected = path == "Pool.Minimum" ? MIN_MASK : CAP_MASK;
            if (global::Probe.Rules.Mask(path) == expected &&
                Read(minimum) is int min && Read(pool.Capacity) is int cap)
            {
                int touched = System.Numerics.BitOperations.PopCount((uint)expected);
                bool passes = path == "Pool.Minimum" ? CheckMinimumChange(min, cap, Total)
                                                      : CheckCapacityChange(min, cap, Total);
                if (passes) return Hit(now, touched);
                global::Probe.Impact.Count("configuration.rules-extra", touched);
            }''')
    helper = helper.replace("MIN_MASK", str(expected_mask("Minimum"))).replace("CAP_MASK", str(expected_mask("Capacity")))
    helper += "\n".join("    " + re.search(rf"private static bool {name}\(.+?;", budget).group(0)
                        for _, _, name, *_ in rules) + "\n"
    helper += direct("Minimum") + "\n" + direct("Capacity") + "\n"

def patch(before, after):
    global source
    if source.count(before) != 1:
        raise ValueError(before)
    source = source.replace(before, after)

patch("    public static IEnumerable<EditProblem> Validate(",
      helper + "\n    public static IEnumerable<EditProblem> Validate(")
patch('''        var rows = fields.Queues;
        var check = new QueueValidation(Read(pool.Minimum), Read(pool.Capacity), rows.Count);''', '''        var minimum = pool.Minimum;
        var now = minimum.Impact;
        global::Probe.Impact.Count("configuration.request");
        var last = checkPool == null && now.Owner is { } owner
            ? prior.GetValue(owner, static _ => new Last()) : null;
        if (last != null)
        {
            bool hit;
            lock (last) hit = last.Reuse(now, minimum, pool);
            if (hit) yield break;
        }
        global::Probe.Impact.Count("configuration.fallback");
        var rows = fields.Queues;
        int count = rows.Count;
        global::Probe.Impact.Count("configuration.totals");
        var check = new QueueValidation(Read(minimum), Read(pool.Capacity), count);''')
patch("            check.Add(key, row.Name.Value, Read(row.Slots));",
      '''            global::Probe.Impact.Count("configuration.row");
            check.Add(key, row.Name.Value, Read(row.Slots));''')
patch('''        foreach (var issue in check.Finish(checkPool).Issues)''', '''        var finished = check.Finish(checkPool);
        if (checkPool == null) global::Probe.Impact.Count("configuration.called");
        if (last != null)
        {
            lock (last)
            {
                last.Accepted = false;
                last.Point = default;
                if (finished.Pool is { } budget && finished.Issues.Count == 0 &&
                    count is > 0 and <= Settings.MaxRows)
                {
                    last.Point = now;
                    last.Total = budget.Allocated;
                    last.Rows = count;
                    last.Accepted = true;
                }
            }
        }
        foreach (var issue in finished.Issues)''')
file.write_text(source)
