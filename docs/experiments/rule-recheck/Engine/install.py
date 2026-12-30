"""Add an experimental generator path to a private copy of the products."""
from pathlib import Path
import shutil
import sys

here = Path(__file__).resolve().parent
root = Path(sys.argv[1]).resolve()
if not (root / ".trial-536").is_file() or (root / ".git").exists() or root in here.parents:
    raise ValueError("Expected a trial copy")
src = root / "products/StructuralView/src"
gen = src / "Immutive.Invariants.Generator"
shutil.copyfile(here / "Selective.cs", gen / "Selective.cs")
shutil.copyfile(here / "Trial.cs", gen / "Trial.cs")
shutil.copyfile(here / "Window.cs", src / "Immutive.Invariants/Window.cs")

def change(file, before, after):
    text = file.read_text()
    if text.count(before) != 1: raise ValueError(f"{file}: expected unique {before}")
    file.write_text(text.replace(before,after))

factory = gen / "Factory.cs"
source = gen / "FactorySource.cs"
session = src / "StructuralView.Editing/EditSession.cs"
change(factory, "var source = new FactorySource(type, properties, resources);",
       """var experiment = new Trial(type, properties, Proof.Immutable(compilation, type, output.CancellationToken));
        var source = new FactorySource(type, properties, resources, experiment);""")
change(factory, '            source.AddCheck($"{guard}', '''            experiment.NextSafe = Proof.Pure(compilation, method, output.CancellationToken);
            experiment.Candidate(method);
            source.AddCheck($"{guard}''')
change(source,"FactoryResources resources)","FactoryResources resources, Trial experiment)")
change(source,'        string field = "Rule"','''        experiment.Capture(condition, code, members);
        string field = "Rule"''')
change(source,'        if (!type.ContainingNamespace.IsGlobalNamespace)','''        experiment.Explain(source);
        if (!type.ContainingNamespace.IsGlobalNamespace)''')
change(source,'            source.Append(descriptors);','''            experiment.Storage(source);
            source.Append(descriptors);''')
change(source, '        source.Append(checks);\n        source.AppendLine($"        if ({errors}.First',
       '''        if (experiment.Enabled) experiment.Emit(source, cache, errors);
        else source.Append(checks);
        source.AppendLine($"        if ({errors}.First''')
change(session, '    private EditProblem[] Combine(EditValidation<T>? result)\n    {', '''    private global::Immutive.Invariants.Window? trial;
    private EditProblem[] Combine(EditValidation<T>? result)
    {
        using var scope = validate == null ? default(global::Immutive.Invariants.Window.Scope?)
            : (trial ??= new()).Enter(HasInvalidInput || draft.Saving || draft.Batching);''')
