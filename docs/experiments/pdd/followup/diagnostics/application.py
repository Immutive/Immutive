"""Run the integrated ConfigurationEditor. Write only to a throwaway checkout."""
from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile
from xml.etree import ElementTree as ET
import json


def main(repo):
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        for name in ("examples/ConfigurationEditor", "design", "products"):
            shutil.copytree(repo / name, root / name,
                            ignore=shutil.ignore_patterns("bin", "obj", "artifacts", "node_modules", ".git"))
        for name in ["app.css", "app.js"]:
            shutil.copy2(repo / "examples" / name, root / "examples" / name)
        folder = root / "examples/ConfigurationEditor"
        project = folder / "ConfigurationEditor.csproj"
        tree = ET.parse(project)
        ET.SubElement(tree.find("PropertyGroup"), "ErrorLog").text = "$(MSBuildProjectDirectory)/diag.sarif"
        tree.write(project)
        model = folder / "Model.cs"
        old = model.read_text()
        start = "[Range(1, 64)] public int Minimum"
        end = "[Range(1, 64)] public int Capacity"
        if old.count(start) != 1 or old.count(end) != 1:
            raise RuntimeError("fixture changed")
        env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US")
        for state, minimum in [("existing",1), ("impossible",5), ("endpoint",4)]:
            text = old
            if minimum != 1:
                text = text.replace(start, start.replace("1,", str(minimum)+",")).replace(end,end.replace("64","4"))
            model.write_text(text)
            command = ["dotnet","build","-c","Release","-m:1","--disable-build-servers","-v:q"]
            build = subprocess.run(command, cwd=folder, env=env, capture_output=True, text=True)
            if build.returncode:
                raise RuntimeError(build.stdout + build.stderr)
            results = json.loads((folder/"diag.sarif").read_text())["runs"][0]["results"]
            notes = [(d["level"],d["message"]) for d in results if d["ruleId"]=="INV004"]
            print(state, "build ok", notes, flush=True)
            if state == "impossible":
                if (len(notes)!=1 or notes[0][0]!="note" or
                    "Minimum [5, 64] <= Capacity [1, 4]" not in str(notes[0][1])):
                    raise RuntimeError(notes)
            elif notes:
                raise RuntimeError(notes)
            if state=="existing":
                subprocess.run(["dotnet","bin/Release/net10.0/ConfigurationEditor.dll","--check"],
                               cwd=folder,env=env,check=True)


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve())
