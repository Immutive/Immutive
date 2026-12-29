"""Read the pinned Atomic cases. Generate both the literal table and the C# branches."""
from pathlib import Path

HERE = Path(__file__).resolve().parent


def load():
    data = {}
    for line in (HERE / "atomic.txt").read_text().splitlines():
        if " Atomic " in line:
            name = line.split()[0]
            if name in data:
                raise ValueError("Duplicate policy")
            data[name] = []
        else:
            state, event, _, reply, target = line.split()
            if (int(state), event) != (len(data[name]) // 2, ("Delivery", "Query")[len(data[name]) % 2]):
                raise ValueError("Rows must be ordered by state and input")
            data[name].append((reply, int(target)))
    if set(data) != {"Print", "Import", "Replace", "ReplaceOnce"}:
        raise ValueError("Unexpected policies")
    # #385 also describes the second valid solution for Print.
    data["PrintRetry"] = data["Print"][:-1] + [("Retry", 1)]
    for name, rows in data.items():
        if len(rows) not in (2, 4) or any(t >= len(rows)//2 or t < 0 for _, t in rows):
            raise ValueError(name)
        for j, (reply, _) in enumerate(rows):
            if reply not in (("Retry", "Confirm") if j % 2 else ("Apply", "Skip")):
                raise ValueError(reply)
    return {name: tuple(rows) for name, rows in data.items()}


def grouped(tables):
    # Group by the complete ordered step table. A self-transition can return the input state.
    groups = {}
    for name, rows in tables.items():
        groups.setdefault(rows, []).append(name)
    lines = []
    for rows, names in groups.items():
        lines.extend(f"case Policy.{n}:" for n in names)
        for m in range(len(rows) // 2):
            test = f"if (s.Memory == {m}) " if m < len(rows) // 2 - 1 else ""
            def state(t):
                return "s" if m == t else f"new State(p, Revision, {t})"
            (a, x), (b, y) = rows[2*m:2*m+2]
            if x == y:
                step = f"new Step(input == Input.Delivery ? Reply.{a} : Reply.{b}, {state(x)})"
            else:
                step = f"input == Input.Delivery ? new Step(Reply.{a}, {state(x)}) : new Step(Reply.{b}, {state(y)})"
            lines.append(f"    {test}return {step};")
    return lines


def generate(tables):
    branches, values = [], []
    for name, rows in tables.items():
        items = [f"new Step(Reply.{r}, new State(Policy.{name}, Revision, {t}))" for r, t in rows]
        values.append("[" + ", ".join(items) + "]")
        branches.append(f"case Policy.{name}:")
        for state in range(len(items) // 2):
            test = f"if (s.Memory == {state}) " if state < len(items) // 2 - 1 else ""
            branches.append(f"    {test}return input == Input.Delivery ? {items[2*state]} : {items[2*state+1]};")
    source = """using System.Runtime.CompilerServices;
enum Policy : byte { POLICIES }
static partial class Rules
{
    static readonly byte[] Sizes = [SIZES];
    static readonly Step[][] Tables = [
        VALUES
    ];
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Step Generated(Policy p, State s, Input input)
    {
        Check(p, s, input);
        switch (p)
        {
            BRANCHES
            default: throw new ArgumentOutOfRangeException(nameof(p));
        }
    }
}
"""
    start = source.index("    [MethodImpl")
    generated = source[start:source.rindex("}")]
    extra = generated.replace("Step Generated", "Step Grouped").replace("BRANCHES", "SHARED")
    source = source[:source.rindex("}")] + extra + "}\n"
    return (source.replace("POLICIES", ", ".join(tables))
            .replace("SIZES", ", ".join(str(len(rows)//2) for rows in tables.values()))
            .replace("VALUES", ",\n        ".join(values))
            .replace("SHARED", "\n            ".join(grouped(tables)))
            .replace("BRANCHES", "\n            ".join(branches)))
