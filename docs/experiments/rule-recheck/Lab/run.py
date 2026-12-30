"""Observe StateMachines in the unmodified WorkflowLab checks. Never omit a call."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("repo", type=Path)
parser.add_argument("stage", type=Path)
args = parser.parse_args()
root = args.stage.resolve()
root.mkdir()
for part in ("examples/WorkflowLab", "products/StateMachines"):
    shutil.copytree(args.repo / part, root / part, ignore=shutil.ignore_patterns("obj", "bin", "packages"))

checks = root / "examples/WorkflowLab/Checks"
library = root / "products/StateMachines/src/Immutive.StateMachines/StateMachine.cs"


def run():
    subprocess.run(["dotnet", "build", "Checks.csproj", "-c", "Release", "-v:q", "-m:1",
                    "-p:UseSharedCompilation=false"], cwd=checks, check=True, stdout=subprocess.DEVNULL)
    deps = json.loads((checks / "bin/Release/net10.0/Checks.deps.json").read_text())
    if {key.split("/")[0] for key in deps["libraries"]} != {"Checks", "Immutive.StateMachines"}:
        raise ValueError("Reassess which products the examples actually use")
    return subprocess.run(["dotnet", "bin/Release/net10.0/Checks.dll"], cwd=checks,
                          text=True, check=True, capture_output=True)


before = run()
original = library.read_text()
line = "internal bool Allows(TState state) => predicate == null || predicate(state);"
if original.count(line) != 1:
    raise ValueError("Inspect the updated StateMachines implementation before tracing")
# Preserve machine identity across struct copies. Encode all integral fields, not custom equality.
probe = r'''private readonly int traceId = Interlocked.Increment(ref RecheckTrace.Next);
    internal bool Allows(TState state)
    {
        bool answer = predicate == null || predicate(state);
        if (predicate is not null) RecheckTrace.Record(traceId, state, answer);
        return answer;
    }'''
library.write_text(original.replace(line, probe) + r'''
internal static class RecheckTrace
{
    internal static int Next;
    internal static void Record(int id, object state, bool answer)
    {
        static string Integer(object? n) => n is int or long
            ? FormattableString.Invariant($"{n}") : throw new NotSupportedException();
        var type = state.GetType();
        if (!type.IsValueType) throw new NotSupportedException();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                  | System.Reflection.BindingFlags.NonPublic;
        string fields = state is int or long ? Integer(state)
            : string.Join(",", type.GetFields(flags).OrderBy(f => f.MetadataToken)
                .Select(f => f.IsInitOnly ? Integer(f.GetValue(state)) : throw new NotSupportedException()));
        if (fields.Length == 0) throw new NotSupportedException();
        Console.Error.WriteLine($"observe {id} {type.FullName} {fields} {answer}");
    }
}
''')
after = run()
if before.stdout != after.stdout or before.stderr or "Workflow Lab passed." not in after.stdout:
    raise ValueError("Checks output changed")

# These three predicates are reviewed, deterministic checks of integer fields.
# Seen-before assumes all earlier states are retained, not a recommended cache.
traces = {}
for row in after.stderr.splitlines():
    prefix, machine, state_type, value, answer = row.split()
    if prefix != "observe":
        raise ValueError(row)
    traces.setdefault((machine, state_type), []).append((value, answer))
if len(traces) != 3:
    raise ValueError("Expected three machines")
print(after.stdout.strip())
print("Shadow only. All predicates executed. No Immutive.Invariants factories in these apps.")
print("machine state calls rejected distinct same_as_last seen_before skipped")
for (machine, state), calls in traces.items():
    seen = {}
    last = None
    adjacent = 0
    for value, answer in calls:
        if seen.setdefault(value, answer) != answer:
            raise ValueError("The same state produced a different predicate result")
        adjacent += last == value
        last = value
    print(machine, state, len(calls), sum(a == "False" for _, a in calls), len(seen),
          adjacent, len(calls) - len(seen), 0)
