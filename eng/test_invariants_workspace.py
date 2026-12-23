"""Prove the Invariants contract check works from the exported inputs alone."""
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from xml.etree import ElementTree as ET
import runpy
import unittest

if __package__:
    from .route import ROOT, SHARED_INPUTS
else:
    from route import ROOT, SHARED_INPUTS


class InvariantsWorkspace(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.work = Path(folder.name).resolve() / "Invariants"
        self.ci = runpy.run_path(str(ROOT / "products/Invariants/eng/ci.py"))
        self.ci["export"](self.work)

    def test_only_required_sources_and_test_inputs(self):
        projects = sorted(self.work.rglob("*.csproj"))
        self.assertEqual(sorted(p.stem for p in projects),
                         ["Immutive.Invariants", "Immutive.Invariants.Generator", "InvariantsContracts"])
        self.assertEqual({p.name for p in (self.work / "src/Inputs").iterdir()}, set(SHARED_INPUTS))
        for project in projects:
            for item in ET.parse(project).iter():
                if item.tag in ("ProjectReference", "Compile", "AdditionalFiles", "None") and "Include" in item.attrib:
                    source = (project.parent / item.get("Include")).resolve()
                    self.assertTrue(source.is_relative_to(self.work) and source.is_file(), source)
        for file in ("tests/UseCase.cs", "tests/Directory.Build.targets", "tests/InvariantsContracts/Text.ja.resx",
                     "global.json", "Directory.Build.props", "src/Directory.Build.props"):
            self.assertTrue((self.work / file).is_file(), file)
        self.assertFalse(any(p.name in ("bin", "obj", ".git") for p in self.work.rglob("*")))

    def test_same_command_in_both_locations(self):
        for script in (self.ci, runpy.run_path(str(self.work / "eng/ci.py"))):
            with self.subTest(script=script["ROOT"]), patch("subprocess.run") as run:
                script["main"]([])
                self.assertEqual([c.args[0][-1] for c in run.call_args_list], ["net10.0", "net11.0"])
                for call in run.call_args_list:
                    self.assertTrue(call.kwargs["check"])
                    self.assertIn("tests/InvariantsContracts", call.args[0])
                    if script is not self.ci:
                        self.assertEqual(call.kwargs["cwd"], self.work)

    def test_no_overwrite_and_no_silent_fallback(self):
        with self.assertRaises(FileExistsError):
            self.ci["export"](self.work)
        other = self.work.parent / "other"
        missing = self.work / "src/Inputs/RuleMessage.cs"
        missing.unlink()
        with self.assertRaises(FileNotFoundError):
            runpy.run_path(str(self.work / "eng/ci.py"))["export"](other)
        self.assertFalse(other.exists())
