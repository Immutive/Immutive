"""Turn the compiled Budget experiment's JSON into the offline comparison."""
from pathlib import Path
import json
import sys

here = Path(__file__).resolve().parent
data = json.dumps(json.loads(Path(sys.argv[1]).read_text(encoding="utf-8")), separators=(",", ":"))
fragment = (here / "compare.html").read_text(encoding="utf-8").replace("/*DATA*/null", data.replace("<", r"\u003c"))
shell = (here.parent / "Live" / "offline.html").read_text(encoding="utf-8")
shell = shell.replace("LIVE LAB　·　288", "OBSERVATION　·　298").replace("生放送の進行表", "100万件の明細と審査")
Path(sys.argv[2]).write_text(shell.replace("<!--console-->", fragment), encoding="utf-8")
