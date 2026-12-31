"""Use the current rules verbatim, enabling Partial without compiling the surrounding applications."""
from pathlib import Path

here = Path(__file__).resolve().parent
root = here.parents[3]
source = ["using System.ComponentModel.DataAnnotations;", "using Immutive.Invariants;"]
for namespace, model in [("ConfigurationEditor", "Budget"), ("BusinessDataManagement", "Allocation")]:
    text = (root / f"examples/{namespace}/Model.cs").read_text(encoding="utf-8")
    start = text.index(f"public sealed partial record {model}\n")
    end = text.index("\n}", start) + 2
    source += [f"namespace {namespace} {{", "[GenerateInvariantFactory(GeneratePartial = true)]",
               text[start:end], "}"]

shipping = (root / "products/StructuralView/website/invariants/Program.cs").read_text(encoding="utf-8")
dispatch = shipping.split("// <snippet dispatchModel>\n")[1].split("// </snippet>")[0]
source += ["namespace Factories {",
           dispatch.replace("[GenerateInvariantFactory]", "[GenerateInvariantFactory(GeneratePartial = true)]"), "}"]
(here / "obj").mkdir(exist_ok=True)
(here / "obj/Models.cs").write_text("\n".join(source) + "\n", encoding="utf-8")
