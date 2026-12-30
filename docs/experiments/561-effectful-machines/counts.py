"""Compare only declarations of the decisions. Common types and constraints are excluded."""
from pathlib import Path
for file, start in [('Prototype/Samples.cs', 'public static readonly Spec'), ('Examples/Baseline.cs', 'internal static readonly StateMachine')]:
    source=Path(file).read_text()
    body=source[source.index(start):source.rindex('}')]
    print(file, len([s for s in body.splitlines() if s.strip()]), "lines,", len("".join(body.split())), "non-whitespace chars")
