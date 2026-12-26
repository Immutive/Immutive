"""Build the same closed graph and strongly typed calls for every tested depth."""
from pathlib import Path

output = Path(__file__).parent / 'Run/obj/Levels.cs'
output.parent.mkdir(exist_ok=True)
parts = ['''#nullable enable
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
[assembly: System.Reflection.AssemblyMetadata("P4a.Update", "P4a.Level10")]
namespace P4a;
''']
create = 'Level1.Create(1)'
patch = 'new Level1Update().WithValue(value)'
for n in range(1, 11):
    level = f'Level{n}'
    child = f'Level{n-1}'
    prop = 'public int Value { get; }'
    rule = '[Invariant(nameof(Value))] private static bool Bounds(int x) => Depth.Test(x, 8);'
    args, values = 'int Value', 'Value'
    if n > 1:
        prop = f'public {child} Child {{ get; }} public int Limit {{ get; }}'
        rule = f'''[Invariant(nameof(Child), nameof(Limit))]
    private static bool Bounds({child} child, int limit) =>
        Depth.Test(child.{('Child.'*(n-2))}Value, limit);'''
        args, values = f'{child} Child, int Limit', 'Child, Limit'
        create = f'{level}.Create({create}, {9-n//2})'
        patch = f'new {level}Update().ChangeChild({patch})'
    parts.append(f'''
[GenerateInvariantFactory]
public sealed partial class {level}
{{
    {prop}
    {rule}
}}
internal static partial class Bind{n}
{{
    [TypedUpdates.Generate]
    private static {level}? Build({level} original, {args}, out string? error)
    {{
        error = {level}.TryCreate({values}, out var result, out var issues) ? null : issues[0].Code;
        return result;
    }}
}}
''')
    if n not in (1, 3, 10):
        continue
    path = 'Child.' * (n-1) + 'Value'
    by_hand, adapter = [], []
    for i in range(1, n+1):
        src = 'root' + '.Child' * (n-i)
        args = 'value' if i == 1 else f'x{i-1}, {src}.Limit'
        by_hand.append(f'if (!Level{i}.TryCreate({args}, out var x{i}, out _)) return null;')
        step = 'SetValue(value)' if i == 1 else f'SetChild(y{i-1})'
        adapter.append(f'var y{i} = Bind{i}.From({src}).{step}.Commit(out _); if (y{i} == null) return null;')
    parts.append(f'''
[GenerateStructureSchema("d{n}"), GenerateStructureEdits]
public sealed record Box{n}({level} Root);
internal static partial class Depth
{{
    internal static readonly {level} Original{n} = {create};
    internal static int Read({level} root) => root.{path};
    private static {level}? Edit{n}({level} root, int value)
    {{
        var e = Box{n}.StructureSchema.BeginEdit(new(root), validation: false);
        e.Batch(f => f.Root.{path}.Set(value));
        return e.TryBuild(out var b, out _) ? b.Root : null;
    }}
    internal static {level}? Run{n}(Mode mode, int value)
    {{
        var root = Original{n};
        switch (mode)
        {{
            case Mode.A: return {patch}.TryApply(root, out _, out _);
            case Mode.B:
                {' '.join(adapter)}
                return y{n};
            case Mode.C:
                {' '.join(by_hand)}
                return x{n};
            case Mode.D: return Edit{n}(root, value);
            default: throw new ArgumentException();
        }}
    }}
}}
''')
output.write_text(''.join(parts))

# Optional counter build only. Fail closed when an upstream call site changes.
here = Path(__file__).resolve().parent
base = here.parents[2]

def instrument(src, project, dest, counter, changes):
    text = (base / src).read_text()
    for old, new in changes:
        if text.count(old) != 1:
            raise ValueError(f'Counter site changed in {src}: {old}')
        text = text.replace(old, new)
    text += f'''
public static class {counter}
{{
    public static int Rules, Roots;
    public static bool Count(bool value) {{ Rules++; return value; }}
}}
'''
    path = here / project / 'obj' / dest
    path.parent.mkdir(exist_ok=True)
    path.write_text(text)

instrument('examples/ConfigurationEditor/Model.cs', 'Config', 'Settings.cs', 'PoolCount', [
    ('=> minimum <= capacity;', '=> PoolCount.Count(minimum <= capacity);'),
    ('=> allocated <= capacity;', '=> PoolCount.Count(allocated <= capacity);'),
    ('if (draft?.Pool', 'PoolCount.Roots++; if (draft?.Pool')])
instrument('examples/BusinessDataManagement/Model.cs', 'Run', 'Orders.cs', 'StockCount', [
    ('=> reserved + quantity <= onHand;', '=> StockCount.Count(reserved + quantity <= onHand);')])
instrument('examples/BusinessDataManagement/Ledger.cs', 'Run', 'Ledger.cs', 'BookCount', [
    ('result = this;', 'BookCount.Roots++; result = this;')])
instrument('products/StructuralView/website/invariants/Program.cs', 'Run', 'Shipping.cs', 'PlanCount', [
    ('=> start <= end;', '=> PlanCount.Count(start <= end);'),
    ('window.End <= deadline;', 'PlanCount.Count(window.End <= deadline);'),
    ('method switch\n        {', 'PlanCount.Count(method switch\n        {'),
    ('_ => false\n        };', '_ => false\n        });')])
