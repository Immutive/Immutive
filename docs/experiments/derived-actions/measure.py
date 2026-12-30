"""Count the same source responsibilities in #492 and this checkout."""
from pathlib import Path
from subprocess import check_output

reference = "81bf56eb4770614801e432ab3d1414491d9d6faef6589d7ea517fea96acf577d"
root = Path(__file__).resolve().parents[3]
app = Path("examples/BusinessDataManagement")


def lines(name, old):
    path = app / name
    text = (check_output(["git", "show", f"{reference}:{path.as_posix()}"], cwd=root)
            if old else (root / path).read_bytes())
    return len(text.splitlines())


parts = [
    ("definition", ["OrderDefinition.cs"], ["OrderRules.cs"]),
    ("domain", ["SaleProblem.cs"], ["SaleProblem.cs"]),
    ("session and words", ["PlanSession.cs", "PlanText.cs"], ["PlanSession.cs", "PlanText.cs"]),
    ("view", ["PlannedOrder.razor"], ["PlannedOrder.razor"]),
    ("existing host + consent", ["Program.cs", "ServerDesk.razor", "Consent.cs"],
     ["Program.cs", "ServerDesk.razor", "Consent.cs"]),
    ("generic", ["Planning.cs"], ["Planning.cs", "Completion.cs", "Interview.cs", "Evidence.cs"]),
]
old = new = 0
for name, before, after in parts:
    a = sum(lines(path, True) for path in before)
    b = sum(lines(path, False) for path in after)
    old += a
    new += b
    print(f"{name:26} {a:4} {b:4} {b-a:+4}   cumulative {old} -> {new}")
