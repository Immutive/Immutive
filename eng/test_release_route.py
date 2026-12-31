"""Exercise candidate isolation with the same synthetic package fixtures as assurance."""
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assurance import evidence
from assurance.test_report import COMMIT, sample
from eng import release_route as rr, route
from eng.file_fixtures import temporary_symlink
from products.Immutability.eng import verify_package as analyzer


def passed_diagnostics(row):
    cases = analyzer.EXPECTED
    runs = [dict(sdk=sdk, tfm=tfm, expected=cases, actual=cases, counts=analyzer.counts(cases))
            for sdk, tfm in analyzer.SDKS]
    totals = {k: sum(run["counts"][k] for run in runs) for k in runs[0]["counts"]}
    return dict(id=row["id"], version=row["version"], commit=row["commit"], repository=route.REPOSITORY,
                sha256=row["sha256"], passed=True, sdks=runs, totals=totals)


class Destinations(unittest.TestCase):
    def test_state_machines_first_public_rc_only(self):
        version = "1.0.0-rc.1"
        tag = "statemachines/v" + version
        self.assertEqual(rr.target(route.STATE_MACHINES, version, "github-release", []), tag)
        for other in ("0.1.0-rc.4", "1.0.0-alpha.1", "1.0.0-beta.1", "1.0.0-rc.2", "1.0.0", "1.0.1-rc.1"):
            with self.subTest(version=other), self.assertRaises(ValueError):
                rr.target(route.STATE_MACHINES, other, "github-release", [])
        for destination in ("nuget.org", "github-packages"):
            for proposed in (version, "1.0.0"):
                with self.subTest(destination=destination, version=proposed), self.assertRaises(ValueError):
                    rr.target(route.STATE_MACHINES, proposed, destination, [])
        with self.assertRaisesRegex(ValueError, "Version conflict"):
            rr.target(route.STATE_MACHINES, version, "github-release", [tag])

    def test_purity_approved_versions_only(self):
        tag = "purity/v1.0.0"
        self.assertEqual(rr.target(route.PURITY, "1.0.0", "github-release", []), tag)
        alpha = "1.1.0-alpha.1"
        self.assertEqual(rr.target(route.PURITY, alpha, "github-release", [tag]), "purity/v" + alpha)
        prior = [tag, "purity/v" + alpha]
        for version in ("1.1.0-alpha.2", "1.1.0-alpha.3"):
            current = "purity/v" + version
            self.assertEqual(rr.target(route.PURITY, version, "github-release", prior), current)
            for dest in ("nuget.org", "github-packages"):
                with self.assertRaises(ValueError):
                    rr.target(route.PURITY, version, dest, prior)
            prior.append(current)
            with self.assertRaises(ValueError):
                rr.target(route.PURITY, version, "github-release", prior)
        for version, dest, known in [
            (alpha, "github-release", [tag, "purity/v" + alpha]),
            (alpha, "nuget.org", []), (alpha, "github-packages", []),
            ("1.1.0-alpha.4", "github-release", []), ("1.1.0", "github-release", []),
            ("1.0.0", "nuget.org", []), ("1.0.0-rc.1", "github-packages", []),
            ("1.0.0", "github-release", [tag]), ("1.0.1", "github-release", []),
            ("1.0.0-rc.5", "github-release", []),
        ]:
            with self.subTest(version=version, destination=dest, known=known), self.assertRaises(ValueError):
                rr.target(route.PURITY, version, dest, known)

    def test_preview_rejected_for_every_destination(self):
        for key in route.PRODUCTS:
            for destination in rr.DESTINATIONS:
                with self.subTest(key=key, destination=destination), self.assertRaises(ValueError):
                    rr.target(key, "1.0.0-preview.1", destination, [])

    def test_all_prerelease_stages_publish_only_to_github_releases(self):
        for key in route.PRODUCTS:
            for suffix in ("alpha.1", "beta.1", "rc.1"):
                version = "1.2.3-" + suffix
                with self.subTest(key=key, version=version):
                    self.assertIsNone(rr.target(key, version, "rehearsal", []))
                    if key in (route.ROLLING, route.PURITY, route.STATE_MACHINES):
                        with self.assertRaises(ValueError):
                            rr.target(key, version, "github-release", [])
                    else:
                        self.assertEqual(rr.target(key, version, "github-release", []), key + "/v" + version)
                    with self.assertRaises(ValueError):
                        rr.target(key, version, "nuget.org", [])
                    if suffix != "rc.1" or key in (route.IMM, route.ROLLING, route.PURITY, route.STATE_MACHINES):
                        with self.assertRaises(ValueError):
                            rr.target(key, version, "github-packages", [])
            with self.assertRaises(ValueError):
                rr.target(key, "1.2.3-dev.1", "github-release", [])

    def test_only_first_rolling_statistics_alpha_can_use_github_releases(self):
        version = "1.0.0-alpha.1"
        tag = "rollingstatistics/v" + version
        self.assertEqual(rr.target("rollingstatistics", version, "github-release", []), tag)
        for other in ("1.0.0", "1.0.0-alpha.2", "1.0.0-beta.1", "1.0.0-rc.1", "1.0.0-dev.1"):
            with self.subTest(version=other), self.assertRaises(ValueError):
                rr.target("rollingstatistics", other, "github-release", [])
        for destination in ("nuget.org", "github-packages"):
            for proposed in (version, "1.0.0", "1.0.0-rc.1"):
                with self.subTest(destination=destination, version=proposed), self.assertRaises(ValueError):
                    rr.target("rollingstatistics", proposed, destination, [])
        with self.assertRaisesRegex(ValueError, "Version conflict"):
            rr.target("rollingstatistics", version, "github-release", [tag])

    def test_new_stable_and_rc(self):
        for destination in ("github-release", "nuget.org"):
            self.assertEqual(rr.target(route.VC, "1.0.10", destination, ["valuecollections/v1.0.9"]),
                             "valuecollections/v1.0.10")
        self.assertIsNone(rr.target(route.VC, "1.0.3-rc.2", "github-packages", []))
        self.assertIsNone(rr.target(route.IMM, "1.0.0-rc.1", "rehearsal", []))

    def test_immutability_110_is_limited_to_new_github_release(self):
        prior = ["immutability/v1.0.1", "immutability/v1.1.0-beta.1"]
        self.assertEqual(rr.target(route.IMM, "1.1.0", "github-release", prior), "immutability/v1.1.0")
        for destination in ("nuget.org", "github-packages"):
            with self.assertRaises(ValueError):
                rr.target(route.IMM, "1.1.0", destination, prior)
        with self.assertRaises(ValueError):
            rr.target(route.IMM, "1.1.0", "github-release", prior + ["immutability/v1.1.0"])
        with self.assertRaises(ValueError):
            rr.target(route.IMM, "1.1.1", "github-release", prior)

    def test_first_immutability_stable_after_alpha(self):
        self.assertEqual(rr.target(route.IMM, "1.0.0", "github-release", ["immutability/v1.0.0-alpha.1"]),
                         "immutability/v1.0.0")

    def test_imported_prereleases_do_not_block_the_next_stable_version(self):
        tags = ["valuecollections/v" + v for v in ["0.1.0-alpha.1", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.0.2"]]
        self.assertEqual(rr.target(route.VC, "1.0.3", "github-release", tags), "valuecollections/v1.0.3")
        self.assertEqual(rr.target(route.VC, "1.0.3", "github-release",
                                  tags + ["valuecollections/v1.0.3-rc.2"]), "valuecollections/v1.0.3")

    def test_prerelease_progression_is_numeric_and_per_product(self):
        prefix = "invariants/v"
        versions = ["0.5.0-alpha.1", "0.5.0-alpha.2", "0.5.0-beta.1", "0.5.0-rc.1", "0.5.0-rc.10",
                    "1.0.0-alpha.1", "1.0.0-rc.1", "1.0.0"]
        for i, version in enumerate(versions):
            prior = [prefix + v for v in versions[:i]]
            self.assertEqual(rr.target(route.INV, version, "github-release", prior), prefix + version)
            for blocked in versions[i:]:
                with self.subTest(version=version, prior=blocked), self.assertRaises(ValueError):
                    rr.target(route.INV, version, "github-release", prior + [prefix + blocked])
        self.assertEqual(rr.target(route.IMM, "1.0.0-rc.1", "github-release",
                                  ["immutability/v1.0.0-beta.1"]), "immutability/v1.0.0-rc.1")
        with self.assertRaises(ValueError):
            rr.target(route.IMM, "1.0.0-rc.1", "github-release", ["immutability/v1.0.0-preview.1"])
        self.assertEqual(rr.target(route.INV, "0.1.0-alpha.1", "github-release",
                                  ["valuecollections/v9.9.9"]), "invariants/v0.1.0-alpha.1")

    def test_old_duplicate_and_cross_channel(self):
        for key, version, where, tags in [
            (route.VC, "1.0.2", "nuget.org", []),
            (route.VC, "1.0.1", "github-release", []),
            (route.VC, "1.0.2-rc.5", "github-packages", []),
            (route.VC, "1.0.4", "github-release", ["valuecollections/v1.0.4"]),
            (route.VC, "1.0.4", "github-release", ["valuecollections/v1.0.10"]),
            (route.VC, "1.0.4", "github-release", ["valuecollections/vbad"]),
            (route.VC, "1.0.4", "github-packages", []),
            (route.VC, "1.0.4-rc.1", "nuget.org", []),
            (route.IMM, "1.0.0", "nuget.org", []),
            (route.IMM, "1.0.2", "github-release", []),
            (route.IMM, "1.0.1", "nuget.org", []),
            (route.IMM, "1.0.1", "github-packages", []),
            (route.IMM, "1.0.1", "github-release", ["immutability/v1.0.1"]),
            (route.IMM, "1.0.0", "github-release", ["immutability/v1.0.0"]),
            (route.IMM, "1.0.0-rc.1", "nuget.org", []),
            (route.IMM, "1.0.0", "github-packages", []),
            (route.IMM, "1.0.0-rc.1", "github-packages", []),
            (route.INV, "0.4.0", "github-release", []),
            (route.VC, "1.0.3", "local-copy", []),
        ]:
            with self.subTest(version=version, where=where, tags=tags), self.assertRaises(ValueError):
                rr.target(key, version, where, tags)


class Transfer(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.feed = self.root / "feed"
        sample(self.feed)
        self.out = self.root / "out"
        self.entries = rr.inventory(self.feed, COMMIT)
        self.version = self.entries[route.VC][0]["version"]

    def prepare(self, key=route.VC, version=None):
        return rr.prepare(self.feed, self.out, self.entries[key], key, version or self.version,
                          "rehearsal", COMMIT, [])

    def check(self, digest, key=route.VC, version=None, destination="rehearsal", commit=COMMIT):
        rr.verify(self.out, digest, key, version or self.version, destination, commit, [])

    def test_inventory_points_to_the_reviewed_examples(self):
        # Independent of profiles.json. Editing uses EditingDomain indirectly,
        # and the two desktop controls share one example with different scopes.
        examples = {
            route.CORE: ("StructuralView/tests/StructuralView.Acceptance", "Schema"),
            route.CORE + ".Validation": ("StructuralView/tests/ValidationContracts", "Rules"),
            route.CORE + ".Editing": ("StructuralView/tests/EditingContracts", "Editing"),
            route.CORE + ".Blazor": ("StructuralView/eng/BlazorModes", "Blazor"),
            route.CORE + ".WinForms": ("StructuralView/examples/DesktopPlayground", "WinForms"),
            route.CORE + ".Wpf": ("StructuralView/examples/DesktopPlayground", "WPF"),
            route.INV_ID: ("StructuralView/tests/InvariantsContracts", "Contracts"),
            route.COLL: ("ValueCollections/tests/Immutive.ValueCollections.Tests", "Equality"),
            route.IMM_ID: ("Immutability/tests/Contracts", "Analyzer"),
            "Immutive.Purity": ("Purity/tests/Contracts", "Hidden inputs"),
            "Immutive.RollingStatistics": ("RollingStatistics/tests/Contracts", "Rolling"),
            "Immutive.StateMachines": ("StateMachines/tests/Contracts", "Transition"),
        }
        rows = {row["id"]: row for group in self.entries.values() for row in group}
        self.assertEqual(examples.keys(), rows.keys())
        for name, (path, subject) in examples.items():
            with self.subTest(package=name):
                self.assertEqual(f"{route.REPOSITORY}/tree/{COMMIT}/products/{path}", rows[name]["reference_source"])
                self.assertIn(subject, rows[name]["scope"])

    def run_verifier(self, command, *, cwd, check, env):
        self.assertTrue(check)
        self.assertEqual(cwd, route.ROOT / route.ROOTS[route.IMM])
        self.assertNotIn("GH_TOKEN", env)
        self.assertNotIn("GITHUB_TOKEN", env)
        self.assertEqual(command[:3], [sys.executable, "-B", "eng/verify_package.py"])
        packages, commit, output = command[3:]
        self.assertEqual(commit, COMMIT)
        self.assertTrue(packages.is_absolute())
        self.assertNotEqual(packages, self.feed)
        package, = packages.iterdir()
        row, = self.entries[route.IMM]
        self.assertEqual(package.name, f"{route.IMM_ID}.{row['version']}.nupkg")
        self.assertEqual(package.read_bytes(), (self.feed / package.name).read_bytes())
        self.assertEqual(sha256(package.read_bytes()).hexdigest(), row["sha256"])
        result = passed_diagnostics(row)
        output.write_bytes(rr.report.encode(result | getattr(self, "invalid", {})))

    @patch.dict("os.environ", GH_TOKEN="test", GITHUB_TOKEN="test")
    @patch.object(rr.subprocess, "run")
    def test_isolated_groups(self, run):
        run.side_effect = self.run_verifier
        for key, entries in self.entries.items():
            self.out = self.root / key
            version = entries[0]["version"]
            digest = self.prepare(key, version)
            self.check(digest, key, version)
            data = json.loads((self.out / "release.json").read_bytes())
            self.assertIs(data["publication"], False)
            self.assertEqual(len(data["sha256"]), 6 if key == route.SV else 1)
            self.assertEqual(len(data["quality"]), len(data["sha256"]))
        run.assert_called_once()
        path = self.root / route.IMM / "quality" / f"{route.IMM_ID}.json"
        row = json.loads(path.read_bytes())
        self.assertEqual(row["checks"]["package_diagnostics"], "pass")
        self.assertEqual(row["checks"]["contracts"], "unverified")
        self.assertEqual(row["package_diagnostics"]["sha256"], row["sha256"])
        self.assertEqual(len(row["package_diagnostics"]["sdks"]), len(analyzer.SDKS))
        self.assertEqual(row["package_diagnostics"]["sdks"][0]["actual"]["View"], "IMM002")

    def test_candidate_checks_before_diagnostics(self):
        row, = self.entries[route.IMM]
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)) as run:
            for change, edit in (("empty", {"checks": {}}),
                                 ("premature", {"checks": dict(row["checks"], package_diagnostics="pass")}),
                                 ("extra", {"package_diagnostics": passed_diagnostics(row)})):
                self.out = self.root / change
                with self.subTest(change=change), patch.dict(row, edit):
                    with self.assertRaisesRegex(ValueError, "candidate checks"):
                        self.prepare(route.IMM, row["version"])
                    self.assertFalse(self.out.exists())
            run.assert_not_called()

    def test_candidate_locations_stop_before_diagnostics(self):
        row, = self.entries[route.IMM]
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)) as run:
            for field in ("report", "json", "reproduction"):
                with self.subTest(field=field), patch.dict(row):
                    self.out = self.root / field
                    del row[field]
                    with self.assertRaisesRegex(ValueError, "candidate location"):
                        self.prepare(route.IMM, row["version"])
                    self.assertFalse(self.out.exists())
            self.out = self.root / "commit"
            with patch.dict(row, commit="b" * 64), self.assertRaisesRegex(ValueError, "candidate commit"):
                self.prepare(route.IMM, row["version"])
            self.assertFalse(self.out.exists())
            run.assert_not_called()

    def test_missing_profile_fields_stop_before_diagnostics(self):
        row, = self.entries[route.IMM]
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)) as run:
            for field in ("reference_source", "scope", "pending"):
                with self.subTest(field=field), patch.dict(row):
                    self.out = self.root / field
                    del row[field]
                    with self.assertRaisesRegex(ValueError, "candidate profile"):
                        self.prepare(route.IMM, row["version"])
                    self.assertFalse(self.out.exists())
            run.assert_not_called()

    @staticmethod
    def inventory_changes(row):
        return {"bytes": row["bytes"] + 1, "license": "Apache-2.0",
                "assets": ["lib/net10.0/Other.dll"],
                "dependencies": [] if row["dependencies"] else [["Other", "1.0.0"]]}

    def test_substituted_inventory_stops_before_diagnostics(self):
        row, = self.entries[route.IMM]
        with patch.object(rr, "package_diagnostics", return_value=passed_diagnostics(row)) as run:
            for field, value in self.inventory_changes(row).items():
                with self.subTest(field=field), patch.dict(row, {field: value}):
                    self.out = self.root / field
                    with self.assertRaisesRegex(ValueError, "inventory"):
                        self.prepare(route.IMM, row["version"])
                    self.assertFalse(self.out.exists())
            run.assert_not_called()

    def test_candidate_locations_even_with_matching_digests(self):
        entries = {entry["id"]: entry for entry in self.entries[route.SV]}
        name = route.CORE + ".Blazor"
        version = entries[name]["version"]
        digest = self.prepare(route.SV, version)
        manifest = self.out / "release.json"
        original = manifest.read_bytes()
        path = self.out / "quality" / f"{name}.json"
        saved = path.read_bytes()
        row = json.loads(saved)
        package = self.out / "packages" / f"{name}.{version}.nupkg"
        expected = (name, version, COMMIT)
        prefix = f"{name}/{version}/candidate/{COMMIT}/"
        self.assertEqual(prefix + "index.html", row["report"])
        self.assertEqual(prefix + "report.json", row["json"])
        self.assertEqual(f"{route.REPOSITORY}/blob/{COMMIT}/assurance/README.md", row["reproduction"])

        for field, wrong in (("report", entries[route.CORE + ".Editing"]["report"]),
                             ("json", row["json"].replace(version, "99.0.0")),
                             ("json", row["json"].replace(COMMIT, "b" * 64)),
                             ("reproduction", row["reproduction"].replace(COMMIT, "main"))):
            path.write_bytes(rr.report.encode(row | {field: wrong}))
            pinned = sha256(path.read_bytes()).hexdigest()
            data = json.loads(original)
            data["quality"][path.name] = pinned
            manifest.write_bytes(rr.report.encode(data))
            with self.subTest(handoff=wrong), self.assertRaisesRegex(ValueError, "candidate location"):
                self.check(sha256(manifest.read_bytes()).hexdigest(), route.SV, version)
            with self.subTest(single=wrong), self.assertRaisesRegex(ValueError, "candidate location"):
                evidence.read("candidate-v1", path, package, expected, pinned)

        path.write_bytes(saved)
        manifest.write_bytes(original)
        self.check(digest, route.SV, version)
        evidence.read("candidate-v1", path, package, expected, sha256(saved).hexdigest())

    def test_substituted_profile_even_with_matching_manifest(self):
        entries = {entry["id"]: entry for entry in self.entries[route.SV]}
        version = entries[route.CORE]["version"]
        digest = self.prepare(route.SV, version)
        manifest = self.out / "release.json"
        original = manifest.read_bytes()
        for field, target, other in (("reference_source", ".Blazor", ".Editing"),
                                     ("scope", ".WinForms", ".Wpf"),
                                     ("pending", ".Editing", ".Validation")):
            path = self.out / "quality" / f"{route.CORE}{target}.json"
            saved = path.read_bytes()
            row = json.loads(saved)
            row[field] = entries[route.CORE + other][field]
            path.write_bytes(rr.report.encode(row))
            data = json.loads(original)
            data["quality"][path.name] = sha256(path.read_bytes()).hexdigest()
            manifest.write_bytes(rr.report.encode(data))
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, "candidate profile"):
                self.check(sha256(manifest.read_bytes()).hexdigest(), route.SV, version)
            path.write_bytes(saved)
            manifest.write_bytes(original)
        self.check(digest, route.SV, version)

    @patch.object(rr.subprocess, "run")
    def test_candidate_checks_even_with_matching_manifest(self, run):
        run.side_effect = self.run_verifier
        for key, entries in self.entries.items():
            self.out = self.root / key
            version = entries[0]["version"]
            digest = self.prepare(key, version)
            manifest = self.out / "release.json"
            original = manifest.read_bytes()
            for entry in entries:
                path = self.out / "quality" / (entry["id"] + ".json")
                saved = path.read_bytes()
                checks = json.loads(saved)["checks"]
                inventory = self.inventory_changes(entry)
                for change, edit in (
                    ("missing", {"checks": {k: v for k, v in checks.items() if k != "coverage"}}),
                    ("failure", {"checks": dict(checks, dependency_scope="failed")}),
                    ("promotion", {"checks": dict(checks, contracts="pass")}),
                    ("signature", {"checks": dict(checks, published_signature="pass")}),
                    ("unknown", {"checks": dict(checks, other="pass")}),
                    ("schema", {"schema": True}),
                    ("missing table", {"checks": None}),
                    *((field, {field: value}) for field, value in inventory.items()),
                ):
                    row = json.loads(saved) | edit
                    path.write_bytes(rr.report.encode(row))
                    data = json.loads(original)
                    data["quality"][path.name] = sha256(path.read_bytes()).hexdigest()
                    manifest.write_bytes(rr.report.encode(data))
                    with self.subTest(package=entry["id"], change=change), self.assertRaisesRegex(
                            ValueError, "inventory" if change in inventory else "candidate checks"):
                        self.check(sha256(manifest.read_bytes()).hexdigest(), key, version)
                path.write_bytes(saved)
                manifest.write_bytes(original)
            self.check(digest, key, version)

    def test_mismatched_or_failed_diagnostics_stop_rehearsal(self):
        version = self.entries[route.IMM][0]["version"]
        with patch.object(rr.subprocess, "run", side_effect=self.run_verifier):
            for change in ({"passed": False}, {"sha256": "0"*64}, {"commit": "b"*64},
                           {"id": route.COLL}, {"version": "99.0.0"}, {"sdks": []}):
                with self.subTest(change=change), self.assertRaises(ValueError):
                    self.invalid = change
                    self.prepare(route.IMM, version)
                self.assertFalse(self.out.exists())
        with patch.object(rr.subprocess, "run", side_effect=subprocess.CalledProcessError(1, "verify")):
            with self.assertRaises(subprocess.CalledProcessError):
                self.prepare(route.IMM, version)
        self.assertFalse(self.out.exists())

    def test_verify_requires_bound_diagnostics_even_with_a_rewritten_digest(self):
        version = self.entries[route.IMM][0]["version"]
        with patch.object(rr.subprocess, "run", side_effect=self.run_verifier):
            self.prepare(route.IMM, version)
        path = self.out / "quality" / f"{route.IMM_ID}.json"
        original = path.read_bytes()
        manifest = self.out / "release.json"
        data = json.loads(manifest.read_bytes())
        for change in ("missing", "partial", "changed"):
            row = json.loads(original)
            runs = row["package_diagnostics"]["sdks"]
            if change == "missing":
                row.pop("package_diagnostics")
            elif change == "partial":
                runs.pop()
            else:
                runs[0]["expected"]["View"] = runs[0]["actual"]["View"] = "IMM001"
            path.write_bytes(rr.report.encode(row))
            data["quality"][path.name] = sha256(path.read_bytes()).hexdigest()
            manifest.write_bytes(rr.report.encode(data))
            with self.subTest(change=change), self.assertRaises(ValueError):
                self.check(sha256(manifest.read_bytes()).hexdigest(), route.IMM, version)

    def test_mismatched_request_or_identity(self):
        prefix, number = self.version.partition("-")[0].rsplit(".", 1)
        other_version = f"{prefix}.{int(number) + 1}"
        with self.assertRaises(ValueError):
            self.prepare(version=other_version)
        digest = self.prepare()
        for args in ({"key": route.IMM}, {"version": other_version}, {"destination": "github-release"},
                     {"commit": "b"*64}):
            with self.subTest(args=args), self.assertRaises(ValueError):
                self.check(digest, **args)
        with self.assertRaises(ValueError):
            self.check("0"*64)

    def test_extras_links_and_corruption(self):
        digest = self.prepare()
        extra = self.out / "other.nupkg"
        extra.touch()
        with self.assertRaises(ValueError):
            self.check(digest)
        extra.unlink()
        for folder in ("packages", "quality"):
            path = next((self.out / folder).iterdir())
            old = path.read_bytes()
            path.write_bytes(old + b" ")
            with self.assertRaises(ValueError):
                self.check(digest)
            path.write_bytes(old)
            backup = self.root / path.name
            path.rename(backup)
            with self.assertRaises(ValueError):
                self.check(digest)
            with self.subTest(symlink=folder), temporary_symlink(path, backup):
                with self.assertRaises(ValueError):
                    self.check(digest)
            backup.rename(path)
        self.check(digest)

    def test_feed_change_after_inspection(self):
        file = next(self.feed.glob("Immutive.ValueCollections.*.nupkg"))
        file.write_bytes(file.read_bytes() + b"tampered")
        with self.assertRaises(ValueError):
            self.prepare()
        self.assertFalse(self.out.exists())

    def test_not_authorized_by_modified_manifest(self):
        self.prepare()
        manifest = self.out / "release.json"
        data = json.loads(manifest.read_bytes())
        data["publication"] = True
        manifest.write_bytes(rr.report.encode(data))
        with self.assertRaises(ValueError):
            self.check(sha256(manifest.read_bytes()).hexdigest())


if __name__ == "__main__":
    unittest.main()
