"""Count hand-authored changes. Ignore blank/comment-only lines, count braces."""
from pathlib import Path
import difflib
here = Path(__file__).parent / "submissions"
def files(key):
    return {("MovingStatistics.cs" if path.name == "on-push.txt" else path.name):
            [s.strip() for s in path.read_text().splitlines() if s.strip() and not s.lstrip().startswith("//")]
            for path in (here/key).glob("*") if path.is_file()}

print("stage,files,added,removed")
for arm in "RABC":
    prev = {}
    for stage in range(4):
        key = arm + str(stage)
        curr = files(key)
        if key == "R0":
            print("R0,,,")
            continue
        add = remove = changed = 0
        if key == "R1":
            changed = add = remove = 1  # make the original class partial
        for name in sorted(set(prev) | set(curr)):
            old, new = prev.get(name, []), curr.get(name, [])
            if old == new: continue
            changed += 1
            for tag, a, b, c, d in difflib.SequenceMatcher(None, old, new, autojunk=False).get_opcodes():
                if tag != "equal":
                    add += d - c
                    remove += b - a
        print(f"{key},{changed},{add},{remove}")
        prev = curr
