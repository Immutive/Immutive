"""Instrument a private source tree without modifying the checkout."""
from pathlib import Path
from subprocess import run

base = "4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba"
root = Path("obj/source")
root.mkdir(parents=True, exist_ok=True)
paths = ["examples/FactorySimulator"]
for product in ("StructuralView", "Immutability", "ValueCollections"):
    paths += [f"products/{product}/src", f"products/{product}/Directory.Build.props"]
paths.append("products/ValueCollections/Directory.Build.targets")
run(["git", "-C", "../../../..", "archive", "-o", Path("obj/inputs.tar").resolve(), base, "--", *paths], check=True)
run(["tar", "-xf", "obj/inputs.tar", "-C", root], check=True)

app = root / paths[0]
sv = root / "products/StructuralView/src"
editing = sv / "StructuralView.Editing"

def change(file, before, after):
    src = file.read_text()
    if src.count(before) != 1:
        raise ValueError(f"Recheck probe {file}: {before}")
    file.write_text(src.replace(before, after))

def start(file, first, section):
    change(file, first, 'using var measure = Meter.Time(Phase.' + section + ');\n        ' + first)

(editing / "Meter.cs").write_text(Path("Meter.cs").read_text())
start(editing / "EditSession.cs", 'if (HasInvalidInput)\n        {\n            candidate = default!', "Draft")
start(app / "Model.cs", "var problems = new List<Problem>();", "Validate")
start(app / "Model.cs", "Price = draft.Price;", "Model")
start(app / "Calculation.cs", "int minutes = factory.Shifts", "Calculate")
start(sv / "Inputs/ClipboardText.cs", "var result = new List<List<string>>();", "Convert")
start(sv / "Inputs/ClipboardText.cs", "if (!s.StartsWith", "Convert")
change(app / "Editor.cs", "out decimal value) =>\n        decimal.TryParse", """out decimal value)
    {
        using var measure = Meter.Time(Phase.Convert);
        return decimal.TryParse""")
change(app / "Editor.cs", "CultureInfo.InvariantCulture, out value);", "CultureInfo.InvariantCulture, out value);\n    }")
change(app / "GridEdit.cs", "var proposed = Draft.StructureSchema.BeginEdit(Working);",
       "if (Method != Route.Current) return BatchPaste(ids, machines, text);\n        var proposed = Draft.StructureSchema.BeginEdit(Working);")
change(editing / "EditSession.cs", "var check = readValidation?.Invoke(false);\n                if (Combine(check).Any(p => !p.Warning) || !TryBuild(out var candidate, out _, expected))",
       """EditValidation<T>? check;
                using (Meter.Time(Phase.Schema))
                {
                    check = readValidation?.Invoke(false);
                    if (Combine(check).Any(p => !p.Warning))
                        throw new EditRange.Rejected(PasteResult.Invalid);
                }
                if (!TryBuild(out var candidate, out _, expected))""")
change(editing / "EditSession.cs", "if (check != null) completeValidation!(check, candidate);",
       "using (Meter.Time(Phase.Schema)) if (check != null) completeValidation!(check, candidate);")
