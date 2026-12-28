"""Replay the seven edits with each of the two compiled versions of Invoice."""
import json
from pathlib import Path
import subprocess

here = Path(__file__).resolve().parent
out = here / "obj" / "demo"
out.mkdir(parents=True, exist_ok=True)
net = here / "Invoice.mmd"
gross = out / net.name
gross.write_text(net.read_text(encoding="utf-8").replace(
    "Net -->|net| Tax", "Subtotal -->|net| Tax"), encoding="utf-8")

traces = {}
# Rebuild even if the earlier diagram has an older timestamp. Finish on the original.
for key, diagram in (("gross", gross), ("net", net)):
    subprocess.run(["dotnet", "build", "-c", "Release", "-t:Rebuild", "-m:1",
                    "-p:UseSharedCompilation=false", f"-p:InvoiceDiagram={diagram}"],
                   cwd=here, check=True)
    path = out / f"{key}.json"
    subprocess.run(["dotnet", "bin/Release/net10.0/Scale.dll", "--flow", path,
                    *(["--gross"] if key == "gross" else [])], cwd=here, check=True)
    traces[key] = json.loads(path.read_text(encoding="utf-8"))

fragment = (here / "diagram.html").read_text(encoding="utf-8")
shell = (here.parent / "Live" / "offline.html").read_text(encoding="utf-8")
shell = shell.replace("LIVE LAB　·　288", "DATA FLOW　·　297").replace("生放送の進行表", "請求額と審査")
data = json.dumps(traces, separators=(",", ":"), sort_keys=True).replace("<", r"\u003c")
view = shell.replace("<!--console-->", fragment.replace("/*DATA*/null", data))
(out / "demo.html").write_text(view, encoding="utf-8")
print(out / "demo.html")
