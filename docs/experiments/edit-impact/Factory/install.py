"""Experimental source lowering for the two linked TryCreate sites of the factory example."""
from pathlib import Path
import re
import sys

root = Path(sys.argv[1]).resolve()
mode = sys.argv[2]
if mode not in ("narrow", "wide") or not (root / ".trial-536").is_file() or (root / ".git").exists():
    raise ValueError("Use an experimental staging directory")
app = root / "examples/FactorySimulator"
model, calc, editor = ((app / name).read_text() for name in ("Model.cs", "Calculation.cs", "Editor.cs"))


def replace(source, before, after):
    if source.count(before) != 1:
        raise ValueError(f"Review this site before testing: {before}")
    return source.replace(before, after)


def between(source, start, end):
    if source.count(start) != 1:
        raise ValueError(start)
    i = source.index(start)
    return source[i:source.index(end, i)]


# This recognizes one layout, not general C# data flow. Select the linked loops,
# then close over the input arrays used by validation, ordering and materialization.
validator = between(model, "        foreach (var row in draft.Shifts)", "        return problems.Distinct()")
materializer = between(model, "        Shifts = new(draft.", "        stepOrder = ")
index = between(model, "        var shifts = ", "\n")
order = between(model, "        breakOrder = ", "\n")
roots = set(re.findall(r"\bdraft\.(\w+)", validator + materializer + index + order))
if not roots or validator.count(".TryCreate(") != 1 or materializer.count(".TryCreate(") != 1:
    raise ValueError("Unexpected validation group")
affected = " || ".join(
    f'change == "{r}" || change.StartsWith("{r}.", StringComparison.Ordinal)' for r in sorted(roots)
)
# A scalar can bypass the rest of validation only for this reviewed pattern:
# one direct copy into the constructor, one independent number check and an
# isolated read in the calculation. The aggregate never escapes to the caller.
constructor = between(model, "    private Factory(Draft draft,", "    public static Draft Sample")
checks = between(model, "    private static IReadOnlyList<Problem> Validate(", "    private static Dictionary<")
number, scalar = re.findall(r'^(        Number\(draft\.(\w+), [^;]+;)$', checks, re.M)[0]
for block, uses in ((constructor, 1), (checks, 1)):
    if len(re.findall(rf"\bdraft\.{scalar}\b", block)) != uses:
        raise ValueError("Additional use of scalar")
if f"{scalar} = draft.{scalar};" not in constructor or scalar in roots or calc.count("factory." + scalar) != 1:
    raise ValueError("Unknown scalar use")
print("factory group", sorted(roots), "independent check", scalar, "mode", mode, flush=True)

model = replace(model, "private Factory(Draft draft, ILookup<int, RateRow>? rates)",
                "private Factory(Draft draft, ILookup<int, RateRow>? rates, Factory? prior)")
model = replace(model, materializer, '''        global::Probe.Impact.Count("factory.construct", draft.Shifts.Length);
        if (prior != null)
        {
            global::Probe.Impact.Count("factory.construct.skip", draft.Shifts.Length);
            Shifts = prior.Shifts;
        }
        else
        {
''' + materializer + '''        }
''')
model = replace(model, order, '        if (prior != null) breakOrder = prior.breakOrder;\n        else ' + order.strip())
model = replace(model, '''public static Factory Build(Draft draft)
    {
        var problems = Validate(draft, out var rates);''', '''public static Factory Build(Draft draft) => BuildPreview(draft, null);

    private static Factory BuildPreview(Draft draft, Factory? prior)
    {
        var problems = ValidatePreview(draft, out var rates, prior != null, false);''')
model = replace(model, 'return new(draft, rates);', 'return new(draft, rates, prior);')
model = replace(model, '''public static IReadOnlyList<Problem> Validate(Draft draft) => Validate(draft, out _);

    private static IReadOnlyList<Problem> Validate(Draft draft, out ILookup<int, RateRow>? rates)''',
                '''public static IReadOnlyList<Problem> Validate(Draft draft) => ValidatePreview(draft, out _, false, false);

    internal static IReadOnlyList<Problem> ValidatePreview(Draft draft, out ILookup<int, RateRow>? rates,
        bool calendar, bool scalarOnly)''')
model = replace(model, '        bool Shape<T>', '''        if (scalarOnly)
        {
            global::Probe.Impact.Count("factory.validate", draft.Shifts.Length);
            global::Probe.Impact.Count("factory.validate.skip", draft.Shifts.Length);
            global::Probe.Impact.Count("factory.scalar");
''' + number + '''
            return problems.Distinct().ToArray();
        }
        bool Shape<T>''')
model = replace(model, index, '        var shifts = calendar ? null : ' + index.split(' = ',1)[1])
model = replace(model, validator, '''        global::Probe.Impact.Count("factory.validate", draft.Shifts.Length);
        if (calendar) global::Probe.Impact.Count("factory.validate.skip", draft.Shifts.Length);
        else
        {
''' + validator.replace("shifts.TryGetValue(", "shifts!.TryGetValue(") + '''        }
''')

calc = replace(calc, '''public static Result Calculate(Draft valid)
    {
        var factory = Build(valid);''', '''public static Result Calculate(Draft valid) => Recalculate(valid, null, false, out _);

    internal static Result Recalculate(Draft valid, Factory? prior, bool scalarOnly, out Factory prepared)
    {
        global::Probe.Impact.Count("factory.build");
        if (scalarOnly)
        {
            // This branch bypasses one Validate loop and one constructor loop.
            global::Probe.Impact.Count("factory.build.skip");
            global::Probe.Impact.Count("factory.validate", valid.Shifts.Length);
            global::Probe.Impact.Count("factory.validate.skip", valid.Shifts.Length);
            global::Probe.Impact.Count("factory.construct", valid.Shifts.Length);
            global::Probe.Impact.Count("factory.construct.skip", valid.Shifts.Length);
        }
        var factory = scalarOnly ? prior! : BuildPreview(valid, prior);
        prepared = factory;''')
calc = replace(calc, 'factory.' + scalar, 'valid.' + scalar)

editor = replace(editor, '    private DraftEditSession session;', '''    private DraftEditSession session;
    private ImpactPoint published;
    private Factory? prepared;''')
editor = replace(editor, 'Preview = Factory.Calculate(model);', '''Preview = Factory.Recalculate(model, null, false, out prepared);
        published = session.Impact;''')
scalar_guard = f'prior != null && change == "{scalar}"' if mode == "wide" else 'false'
editor = replace(editor, '        Problems = [.. state.Invalid.Select', f'''        var now = session.Impact;
        var change = !rebuild && prepared != null && state.Invalid.Count == 0
            ? now.ChangeSince(published) : null;
        var prior = change != null && !global::Probe.Rules.Affected(change) && !({affected})
            ? prepared : null;
        prepared = null;
        published = default;
        bool scalarOnly = {scalar_guard};
        Problems = [.. state.Invalid.Select''')
editor = replace(editor, '.. Factory.Validate(Working)];', '.. Factory.ValidatePreview(Working, out _, prior != null, scalarOnly)];')
editor = replace(editor, 'Preview = Factory.Calculate(Valid);', '''Preview = Factory.Recalculate(Valid, Held ? null : prior, !Held && scalarOnly, out var fresh);
        if (!Held)
        {
            prepared = fresh;
            published = now;
        }''')

for name, source in (("Model.cs", model), ("Editor.cs", editor), ("Calculation.cs", calc)):
    (app / name).write_text(source)
