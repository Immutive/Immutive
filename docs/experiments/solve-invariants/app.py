"""Build the two trusted examples and run solver probes in a disposable directory."""
import shutil
import subprocess
import tempfile
from pathlib import Path

here = Path(__file__).resolve().parent
apps = here.parents[2] / "examples"


def run(test):
    with tempfile.TemporaryDirectory() as temp:
        work = Path(temp)
        # Keep both projects and all their references intact. Replace only the
        # order app entry point for this build, without starting a web server.
        shutil.copyfile(here / "CheckOrder.cs", work / "CheckOrder.cs")
        targets = work / "Experiment.targets"
        targets.write_text("""<Project>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'BusinessDataManagement'">
    <Compile Remove="Program.cs" />
    <Compile Include="$(MSBuildThisFileDirectory)CheckOrder.cs" />
  </ItemGroup>
</Project>
""", encoding="utf-8")

        def build(name):
            project = apps / name / (name + ".csproj")
            subprocess.run(["dotnet", "build", project, "-c", "Release", "-m:1", "-v:q",
                            "--artifacts-path", work, "-p:NuGetAudit=false",
                            f"-p:CustomAfterMicrosoftCommonTargets={targets}"], check=True)
            return work / "bin" / name / "release" / (name + ".dll")

        order = build("BusinessDataManagement")
        subprocess.run(["dotnet", order], cwd=work, check=True)
        lines = [f"L{i}=1..100" for i in range(1, 21)]
        for reserved, status in [(19, 0), (20, 1)]:
            test(order, "BusinessDataManagement.Batch", [f"Reserved={reserved}", *lines], status)

        allocation = "BusinessDataManagement.Allocation"
        test(order, allocation, ["OnHand=40", "Reserved=40", "Quantity=0..100"], 1)
        for minimum, status in [(27, 0), (28, 1)]:
            test(order, allocation, ["OnHand=40", "Reserved=13..2147483647",
                                     f"Quantity={minimum}..2147483647"], status)

        budget = build("ConfigurationEditor")
        test(budget, "ConfigurationEditor.Budget", ["Minimum=8", "Capacity=1..7", "Allocated=8"], 1)
