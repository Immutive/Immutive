"""Offline unit and boundary tests. No package is sent to a network service."""
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

if __package__:
    from . import route as r
else:
    import route as r


class Selection(unittest.TestCase):
    def setUp(self):
        self.rules = r.check_manifest()

    def test_paths(self):
        both = [r.SV, r.INV]
        all_products = list(r.CHECK_PRODUCTS)
        for path, expected in (
            ("products/StructuralView/src/StructuralView.Blazor/Editor.cs", [r.SV]),
            ("products/StructuralView/src/StructuralView/Engine/Schema.cs", [r.SV]),
            ("products/Invariants/eng/ci.py", both),
            ("products/StructuralView/src/Inputs/DisplayResourcePattern.cs", both),
            ("products/StructuralView/src/Inputs/RuleMessage.cs", both),
            ("products/StructuralView/src/Immutive.Invariants/RuleMessage.cs", both),
            ("products/StructuralView/src/Inputs/ResourceText.cs", both),
            ("products/StructuralView/eng/products.json", both),
            ("products/ValueCollections/AGENTS.md", [r.VC]),
            ("products/Immutability/src/Immutive.Immutability/MarkerGenerator.cs", [r.IMM]),
            ("checks/Immutability/consumer.py", [r.IMM]),
            ("products/RollingStatistics/src/Immutive.RollingStatistics/Window.cs", ["rollingstatistics"]),
            ("products/Purity/src/Immutive.Purity/PurityAnalyzer.cs", [r.PURITY]),
            ("products/Purity/tests/Program.cs", [r.PURITY]),
            ("products/Purity/eng/ci.py", [r.PURITY]),
            ("checks/Purity/consumer.py", [r.PURITY]),
            ("products/Optimize/src/Immutive.Optimize.Generator/Generator.cs", [r.OPTIMIZE]),
            ("products/Optimize/eng/ci.py", [r.OPTIMIZE]),
            ("products/SemanticCollections/src/Immutive.Collections.Abstractions/ISortedSequence.cs",
             [r.SEMANTIC_COLLECTIONS]),
            ("products/SemanticCollections/src/Immutive.SemanticCollections/SortedSequence.cs", [r.SEMANTIC_COLLECTIONS]),
            ("products/Interning/src/Immutive.Interning/InterningContext.cs", [r.INTERNING]),
            ("products/Memoization/src/Immutive.Memoization/Memoize.cs", [r.MEMOIZATION]),
            ("products/StateMachines/src/Immutive.StateMachines/Operation.cs", [r.STATE_MACHINES]),
            ("products/StateMachines/samples/Workflows/Program.cs", [r.STATE_MACHINES]),
            ("eng/products.json", all_products),
            ("products/Unknown/src/X.cs", all_products),
            ("products/ValueCollections/../x", all_products),
            ("StructuralView/src/Engine.cs", all_products),
        ):
            with self.subTest(path=path):
                self.assertEqual(r.select([path], self.rules)["products"], expected)

    def test_shared_workspace_is_not_a_shared_build_for_every_edit(self):
        for path, expected in [
                ("website/check.py", [r.SV]), ("eng/ci.py", [r.SV]),
                ("tests/InvariantsContracts/Example.cs", [r.INV]),
                ("tests/ValidationContracts/Example.cs", [r.SV]),
                ("tests/InvariantsEditingContracts/Example.cs", [r.SV, r.INV]),
                ("tests/UseCase.cs", [r.SV, r.INV]), ("src/Inputs/ResourceText.cs", [r.SV, r.INV])]:
            with self.subTest(path=path):
                self.assertEqual(r.select(["products/StructuralView/" + path], self.rules)["direct"], expected)

    def test_invariants_entry_point(self):
        chosen = r.select(["products/Invariants/eng/ci.py"], self.rules)
        self.assertEqual(chosen["direct"], [r.INV])
        self.assertEqual(chosen["dependents"], [r.SV])

    def test_downstream_not_direct(self):
        result = r.select(["products/StructuralView/src/Immutive.Invariants/Invariants.cs",
                           "products/ValueCollections/docs/a.md"], self.rules)
        self.assertEqual(result["direct"], [r.INV, r.VC])
        self.assertEqual(result["dependents"], [r.SV])

    def test_site_and_docs_do_not_expand_product_checks(self):
        docs = ["portal/views.py", "design/brand.py", "docs/routing.md", "README.md",
                "policy/development.md", ".agents/skills/immutive-development/SKILL.md",
                ".github/workflows/pages-route.yml", ".github/workflows/integration.yml",
                ".github/workflows/pages-release.yml", "eng/integration_inputs.py", "eng/website_ci.py"]
        for path in (".github/workflows/products.yml", "policy/new.md", ".agents/skills/other/SKILL.md"):
            self.assertEqual(r.select(docs + [path], self.rules)["direct"], list(r.CHECK_PRODUCTS), path)
        self.assertEqual(r.select(docs, self.rules)["direct"], [])
        self.assertEqual(r.select(docs + ["products/ValueCollections/tests/X.cs"], self.rules)["direct"], [r.VC])
        self.assertEqual(r.select(docs, self.rules, "deleted")["direct"], list(r.CHECK_PRODUCTS))

    def test_unknown_revisions(self):
        for base in ("", "0"*40, "nonsense", "f"*64):
            self.assertEqual(r.route(base, "a"*40, self.rules)["products"], list(r.CHECK_PRODUCTS))

    def test_offline_readers_still_run_in_governance(self):
        paths = ["eng/vc_evidence.py", "eng/vc_coverage.py", "eng/test_vc_evidence.py", "eng/test_vc_hashes.py",
                 "eng/report_links.py", "eng/test_report_links.py"]
        for path in paths:
            self.assertEqual(r.select([path], self.rules)["direct"], [], path)
        self.assertEqual(r.select(paths + ["docs/quality.md"], self.rules)["direct"], [])
        self.assertEqual(r.select(paths, self.rules, "diff-unavailable")["direct"], list(r.CHECK_PRODUCTS))
        for other in ("eng/release_route.py", "eng/release_handoff.py", "eng/report_links_extra.py",
                      "eng/vc_hashes.py", "eng/vc_coverage2.py", "eng/test_vc_other.py", "eng/route.py",
                      "products/ValueCollections/eng/coverage_summary.py", "products/Invariants/src/X.cs"):
            self.assertEqual(r.select(paths + [other], self.rules), r.select([other], self.rules), other)
        workflow = (r.ROOT / ".github/workflows/governance.yml").read_text(encoding="utf-8")
        push = workflow.split("  push:", 1)[1].split("  pull_request:", 1)[0]
        for expected in ("eng/vc_evidence.py", "eng/vc_coverage.py", "eng/report_links.py", "eng/test_*.py"):
            self.assertIn(f"'{expected}'", push)
        self.assertIn("python3 -B -m unittest discover -s eng", workflow)

    def test_git_add_rename_delete_and_empty(self):
        with TemporaryDirectory() as folder:
            root = Path(folder)
            def git(*args):
                return subprocess.check_output(["git", "-c", "user.name=Trial", "-c",
                    "user.email=trial@example.invalid", *args], cwd=root, text=True).strip()

            def commit():
                git("add", "-A")
                git("commit", "--allow-empty", "-q", "-m", "test")
                return git("rev-parse", "HEAD")

            git("init", "-q")
            first = commit()
            old = root / "products/Immutability/src/a b.cs"
            new = root / "products/ValueCollections/src/another.cs"
            old.parent.mkdir(parents=True)
            new.parent.mkdir(parents=True)
            old.write_text("sample")
            added = commit()
            self.assertEqual(r.route(first, added, self.rules, root)["products"], [r.IMM])
            old.rename(new)
            moved = commit()
            new.unlink()
            removed = commit()
            self.assertEqual(r.route(added, moved, self.rules, root)["direct"], [r.VC, r.IMM])
            self.assertEqual(r.route(moved, removed, self.rules, root)["direct"], [r.VC])
            self.assertEqual(r.route(added, added, self.rules, root)["direct"], list(r.CHECK_PRODUCTS))
            reader = root / "eng/vc_evidence.py"
            reader.parent.mkdir()
            reader.write_text("test")
            offline = commit()
            self.assertEqual(r.route(removed, offline, self.rules, root)["direct"], [])
            self.assertEqual(r.route(offline, removed, self.rules, root)["direct"], list(r.CHECK_PRODUCTS))
            links = reader.with_name("report_links.py")
            reader.rename(links)
            renamed = commit()
            self.assertEqual(r.route(offline, renamed, self.rules, root)["fallback"], "offline-check-removed")
            self.assertEqual(r.route(removed, renamed, self.rules, root)["direct"], [])
            self.assertEqual(r.route(renamed, offline, self.rules, root)["fallback"], "offline-check-removed")

    def test_history(self):
        result = r.replay(self.rules)
        self.assertEqual((result["pullRequests"], result["paths"]), (40, 515))
        rows = json.loads((r.ROOT / "evidence/changes.json").read_text())
        direct = [r.select([f"products/{row['repo']}/{p}" for p in row["paths"]], self.rules)["direct"]
                  for row in rows]
        self.assertEqual(direct.count([r.VC]), 20)
        self.assertEqual(direct.count([r.SV]), 2)
        self.assertEqual(direct.count([r.SV, r.INV]), 18)


class Boundaries(unittest.TestCase):
    def setUp(self):
        self.rules = r.manifest()
        self.temp = TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

    def test_duplicate_key_and_product_mix(self):
        with self.assertRaises(ValueError):
            json.loads('{"schema":1,"schema":1}', object_pairs_hook=r.unique)
        folder = self.root / "eng"
        folder.mkdir()
        products = r.check_manifest()
        products[r.IMM]["packages"] = products[r.VC]["packages"]
        (folder / "products.json").write_text(json.dumps({"schema": 1, "products": products}))
        with self.assertRaises(ValueError):
            r.manifest(self.root)

    def test_development_products_are_checked_but_not_released(self):
        for key, package in ((r.OPTIMIZE, "Immutive.Optimize"), (r.MEMOIZATION, None),
                             (r.INTERNING, None), (r.SEMANTIC_COLLECTIONS, None)):
            with self.subTest(key=key):
                products = r.check_manifest()
                self.assertEqual(products[key]["packages"], [package] if package else [])
                self.assertEqual(products[key]["dependsOn"], [])
                self.assertNotIn(key, self.rules)
                self.assertFalse(r.tag_version(key, "1.0.0"))
                self.assertFalse(r.candidate_version(key, "0.1.0-alpha.1"))
                # Changing a manifest entry alone cannot enable publication.
                products[key]["tagPrefix"] = key + "/v"
                with patch.object(r, "read", return_value=products), self.assertRaises(ValueError):
                    r.manifest()

    def test_reference_rejected(self):
        products = r.check_manifest()
        # Mirror project declarations only. Output paths and external tools are not required.
        for name in set(r.ROOTS.values()):
            src = r.ROOT / name
            files = list((src / "src").glob("*/*.csproj"))
            if name == r.SV_ROOT:
                files.extend(src / "src/Inputs" / file for file in r.SHARED_INPUTS)
            if name in (r.SV_ROOT, r.ROOTS[r.VC]):
                files.append(src / "eng/products.json")
            for source in files:
                file = self.root / source.relative_to(r.ROOT)
                file.parent.mkdir(parents=True, exist_ok=True)
                file.write_bytes(source.read_bytes())
        audit = r.audit(products, self.root)
        self.assertEqual(audit["packages"], 13)
        self.assertEqual(audit["linkedSources"], [])
        self.assertEqual(len(audit["sharedInputs"]), 4)
        for key, name in ((r.PURITY, "Immutive.Purity.CodeFixes"), (r.OPTIMIZE, "Immutive.Optimize.Generator"),
                          (r.MEMOIZATION, "Immutive.Memoization"), (r.INTERNING, "Immutive.Interning"),
                          (r.INTERNING, "Immutive.Interning.Generator"),
                          (r.SEMANTIC_COLLECTIONS, "Immutive.Collections.Abstractions"),
                          (r.SEMANTIC_COLLECTIONS, "Immutive.SemanticCollections")):
            helper = self.root / r.ROOTS[key] / "src" / name / (name + ".csproj")
            original = helper.read_text()
            helper.write_text(original.replace("<IsPackable>false", "<IsPackable>true"))
            with self.subTest(key=key), self.assertRaises(ValueError):
                r.audit(products, self.root)
            helper.write_text(original)
        src = self.root / r.SV_ROOT / "src"
        for project, effect in (
            ("Immutive.Invariants", ("../Inputs/RuleMessage.cs", "../StructuralView/RuleMessage.cs")),
            ("StructuralView.Validation", ("../Inputs/RuleMessage.cs", "../Immutive.Invariants/RuleMessage.cs")),
            ("Immutive.Invariants.Generator", ("../Inputs/DisplayResourcePattern.cs", "../Inputs/Other.cs")),
            ("StructuralView", ("Compile Include=", "None Include=")),
            ("StructuralView.Editing", ("../Inputs/Scalar.cs", "../Inputs/RuleMessage.cs")),
            ("StructuralView.Editing", ("../Inputs/Scalar.cs", "../Inputs/*.cs")),
        ):
            with self.subTest(project=project):
                path = src / project / (project + ".csproj")
                original = path.read_text()
                self.assertIn(effect[0], original)
                path.write_text(original.replace(*effect))
                with self.assertRaises(ValueError):
                    r.audit(products, self.root)
                path.write_text(original)
        for key in (r.IMM, r.ROLLING, r.PURITY, r.OPTIMIZE, r.STATE_MACHINES, r.MEMOIZATION, r.INTERNING, r.SEMANTIC_COLLECTIONS):
            target = next((self.root / r.ROOTS[key] / "src").glob("*/*.csproj"))
            initial = target.read_text()
            for edge in ('<PackageReference Include="Immutive.ValueCollections" />',
                         '<ProjectReference Include="../../../other.csproj" />',
                         '<Compile Include="../../../Other/secret.cs" />'):
                target.write_text(initial.replace("</Project>", f"<ItemGroup>{edge}</ItemGroup></Project>"))
                with self.subTest(key=key, edge=edge), self.assertRaises(ValueError):
                    r.audit(products, self.root)
            target.write_text(initial)

    def create_feed(self, key, version, commit, dependency=""):
        feed = self.root / (key + version)
        feed.mkdir(exist_ok=True)
        for package in self.rules[key]["packages"]:
            with ZipFile(feed / f"{package}.{version}.nupkg", "w") as archive:
                tfm = "net10.0-windows7.0" if package.endswith((".Wpf", ".WinForms")) else "net10.0"
                folder = "analyzers/dotnet/cs" if key in (r.IMM, r.PURITY) else f"lib/{tfm}"
                suffix = ".Analyzers" if key in (r.IMM, r.PURITY) else ""
                archive.writestr(f"{folder}/{package}{suffix}.dll", b"MZ")
                metadata = dependency
                if key == r.VC and "projectUrl" not in metadata:
                    metadata += f"<projectUrl>{r.VC_PROJECT_URL}</projectUrl>"
                for name in r.EXPECTED[package]:
                    floor = r.read(r.ROOT / r.SV_ROOT / "eng/products.json")[r.SV]["invariantsMinimum"]
                    required = floor if name == "Immutive.Invariants" else version
                    metadata += f'<dependency id="{name}" version="{required}"/>'
                archive.writestr(package + ".nuspec", f"""<package xmlns="urn:test"><metadata>
                  <id>{package}</id><version>{version}</version>
                  <license type="expression">MIT</license>
                  <repository url="{r.REPOSITORY}" commit="{commit}"/>{metadata}
                  </metadata></package>""")
        return feed

    def test_retired_project_page_is_not_a_release_target(self):
        feed = self.create_feed(r.VC, "1.2.3", "a"*64,
                                "<projectUrl>https://github.com/Immutive/ValueCollections</projectUrl>")
        with self.assertRaisesRegex(ValueError, "project URL"):
            r.candidate(self.rules, r.VC, "1.2.3", feed, "a"*64, "valuecollections/v1.2.3")

    def test_release_groups(self):
        for key in self.rules:
            feed = self.create_feed(key, "1.2.3", "a"*64)
            tag = key + "/v1.2.3"
            floor = r.read(r.ROOT / r.SV_ROOT / "eng/products.json")[r.SV]["invariantsMinimum"]
            if key == r.SV and (floor.startswith("0.") or "-" in floor):
                with self.assertRaisesRegex(ValueError, "Stable StructuralView needs stable Invariants"):
                    r.candidate(self.rules, key, "1.2.3", feed, "a"*64, tag)
                tag = None
            result = r.candidate(self.rules, key, "1.2.3", feed, "a"*64, tag)
            self.assertFalse(result["publication"])
            self.assertEqual(len(result["sha256"]), 6 if key == r.SV else 1)
            for other in ["v1.2.3", "unknown/v1.2.3", key + "/v1.2.4"]:
                with self.assertRaises(ValueError):
                    r.candidate(self.rules, key, "1.2.3", feed, "a"*64, other)
            next(feed.iterdir()).unlink()
            with self.assertRaises(ValueError):
                r.candidate(self.rules, key, "1.2.3", feed, "a"*64)

    def test_stable_dependency_floor(self):
        for floor in ("0.4.0", "1.0.0-alpha.1", "1.0.0-rc.1", "1.0.0"):
            with self.subTest(floor=floor), patch.object(r, "read", return_value={r.SV: {"invariantsMinimum": floor}}):
                feed = self.create_feed(r.SV, "1.2.3", "a"*64)
                args = (self.rules, r.SV, "1.2.3", feed, "a"*64, "structuralview/v1.2.3")
                if floor == "1.0.0":
                    self.assertEqual(len(r.candidate(*args)["sha256"]), 6)
                else:
                    with self.assertRaisesRegex(ValueError, "Stable StructuralView needs stable Invariants"):
                        r.candidate(*args)

    def test_scope_checks(self):
        version = "0.1.0-dev.1"
        feed = self.create_feed(r.IMM, version, "a"*40)
        r.candidate(self.rules, r.IMM, version, feed, "a"*40)
        for name, v, sha, tag in [(r.IMM, version, "b"*40, None),
                                  (r.VC, version, "a"*40, None),
                                  (r.IMM, "0.1.0-dev.2", "a"*40, None),
                                  (r.IMM, version, "a"*40, "immutability/v"+version)]:
            with self.assertRaises(ValueError):
                r.candidate(self.rules, name, v, feed, sha, tag)
        (feed / "unexpected").touch()
        with self.assertRaises(ValueError):
            r.candidate(self.rules, r.IMM, version, feed, "a"*40)

    def test_canonical_prerelease_naming(self):
        for key in r.PRODUCTS:
            for suffix in ("alpha.1", "beta.1", "rc.1", "rc.10"):
                version = "1.2.3-" + suffix
                with self.subTest(key=key, version=version):
                    self.assertTrue(r.tag_version(key, version))
                    feed = self.create_feed(key, version, "b"*64)
                    self.assertFalse(r.candidate(self.rules, key, version, feed, "b"*64)["publication"])
                    tag = key + "/v" + version
                    self.assertEqual(r.candidate(self.rules, key, version, feed, "b"*64, tag)["tag"], tag)
                    with self.assertRaises(ValueError):
                        r.candidate(self.rules, key, version, feed, "b"*64, tag + ".1")
            for version in ("01.2.3-alpha.1", "1.2.3-alpha.0", "1.2.3-beta.01",
                            "1.2.3-RC.1", "1.2.3-rc", "1.2.3-rc.1+local",
                            "1.2.3-preview.2", "1.2.3-nightly.1", "1.2.3-rc.1\n"):
                with self.subTest(key=key, version=version):
                    self.assertFalse(r.tag_version(key, version))
                    self.assertFalse(r.candidate_version(key, version))
            self.assertTrue(r.candidate_version(key, "1.2.3-dev.1"))
            self.assertFalse(r.tag_version(key, "1.2.3-dev.1"))

    def test_preview_is_neither_a_candidate_nor_a_tag(self):
        version = "1.0.0-preview.1"
        for key in r.PRODUCTS:
            feed = self.create_feed(key, version, "b"*64)
            for tag in (None, key + "/v" + version):
                with self.subTest(key=key, tag=tag), self.assertRaises(ValueError):
                    r.candidate(self.rules, key, version, feed, "b"*64, tag)

    def test_unexpected_dependency(self):
        # The StateMachines sample uses Invariants, but the package must remain independent.
        for key, version in ((r.VC, "1.2.3-rc.1"), (r.STATE_MACHINES, "1.0.0-rc.1")):
            feed = self.create_feed(key, version, "b"*64,
                                    '<dependencies><dependency id="Immutive.Invariants" version="1.5.0" /></dependencies>')
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "Unexpected dependencies"):
                r.candidate(self.rules, key, version, feed, "b"*64)


if __name__ == "__main__":
    unittest.main()
