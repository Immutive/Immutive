"""Re-use the pinned #444 generator and session without vendoring copies."""
from pathlib import Path
from shutil import copy2
from subprocess import check_output

commit = "6a65cb8273c4a5d71d3f36c99e0ffec214e7596eedb70fe3b89c20f0705d292b"
for directory, files in {
    "Compiler": ["Compiler.csproj", "Observe.cs", "Inspect.cs"],
    "Trials": ["Trials.csproj", "Trial.cs", "Controls.cs", "Plan.cs", "Copy.cs", "CheckCases.cs"]
}.items():
    dst = Path("obj") / directory
    dst.mkdir(parents=True, exist_ok=True)
    for file in files:
        source = f"docs/experiments/optimize-evidence/{directory}/{file}"
        text = check_output(["git", "show", f"{commit}:{source}"], text=True)
        if file.endswith(".csproj"):
            text = text.replace("../../../../", "../../../../../")
        if file == "Observe.cs":
            for method in ("Validate", "Calculate"):
                text = text.replace(f"=> Trial.{method}(input);", f"=> Probe.{method}(input);")
            text = text.replace("Trial.Built(input,Factory.Build(input))", "Trial.Built(input,Probe.Build(input))")
        (dst / file).write_text(text)
for name in ["Checks", "Workload", "Probe", "Program"]:
    copy2(name + ".cs", Path("obj/Trials") / (name + ".cs"))
