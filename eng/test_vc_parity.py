from pathlib import Path
from tempfile import TemporaryDirectory
import json
import shutil
import subprocess
import sys
import unittest
from unittest.mock import call, patch
from zipfile import ZipFile

if __package__:
    from . import vc_parity as parity
else:
    import vc_parity as parity


class Migration(unittest.TestCase):
    def test_release_route_link_is_portable(self):
        route = "docs/release-route.md"
        self.assertTrue((parity.ROOT / route).is_file())
        link = f"({parity.REPO}/blob/main/{route})"
        self.assertIn(link, (parity.VC / "AGENTS.md").read_text(encoding="utf-8"))

    def test_check_in_product_only_copy(self):
        with TemporaryDirectory() as temp:
            root = Path(temp) / parity.PRODUCT
            shutil.copytree(parity.VC, root, ignore=shutil.ignore_patterns(".git", "bin", "obj", "artifacts", "__pycache__"))
            check = [sys.executable, "-B", "eng/validate.py", "--check"]
            result = subprocess.run(check, cwd=root, check=True, capture_output=True, encoding="utf-8")
            self.assertIn("OK (skipped=4)", result.stderr)
            report = json.loads((root / "artifacts/verification.json").read_bytes())
            self.assertEqual(("passed", "check-product"), (report["status"], report["mode"]))
            # If this is a monorepo checkout without the shared engine, fail closed.
            marker = Path(temp) / "eng/products.json"
            marker.parent.mkdir()
            marker.write_text("{}")
            self.assertNotEqual(0, subprocess.run(check, cwd=root, capture_output=True).returncode)

    def test_run_product_validators_without_rewriting(self):
        with TemporaryDirectory() as temp, patch.object(parity, "run") as run:
            baseline = Path(temp) / "Immutive.ValueCollections.1.0.0.nupkg"
            baseline.write_bytes(b"fixture")
            with patch.object(parity, "BASELINE", parity.sha256(b"fixture").hexdigest()), \
                    patch.object(parity, "OUT", Path(temp)), self.assertRaises(FileNotFoundError):
                parity.verify(baseline)
            self.assertEqual(run.call_args_list, [
                call("eng/check_publication_evidence.py", "--release"),
                call("eng/validate.py", "--baseline", baseline),
                call("eng/check_aot.py", "artifacts", "--candidate-report", "artifacts/verification.json"),
                call("eng/quality/probe.py"),
                call("-m", "unittest", "discover", "-s", "eng/quality"),
            ])

    def test_reject(self):
        with TemporaryDirectory() as temp:
            path = Path(temp) / "Immutive.ValueCollections.1.0.0.nupkg"
            path.write_bytes(b"incorrect")
            with self.assertRaisesRegex(ValueError, "baseline"):
                parity.verify(path)

    def test_release_is_verified_and_cannot_be_replaced_by_another_validated_build(self):
        release = parity.release_route
        route = release.route
        commit, version, name = "a" * 40, "1.1.0", route.COLL
        with TemporaryDirectory() as temp, patch.object(parity, "run") as run, \
                patch.object(parity, "git", return_value=commit.encode()):
            root = Path(temp)
            baseline = root / f"{name}.1.0.0.nupkg"
            baseline.write_bytes(b"baseline")
            feed = root / "feed"
            feed.mkdir()
            source = feed / f"{name}.{version}.nupkg"
            with ZipFile(source, "w") as z:
                z.writestr(f"lib/net10.0/{name}.dll", b"MZsample")
                z.writestr(name + ".nuspec", f"""<package><metadata>
                    <id>{name}</id><version>{version}</version><projectUrl>{route.VC_PROJECT_URL}</projectUrl>
                    <license type="expression">MIT</license>
                    <repository url="{route.REPOSITORY}" commit="{commit}"/></metadata></package>""")
            row = dict(product=route.VC, id=name, version=version, commit=commit, stage="candidate",
                       bytes=source.stat().st_size, license="MIT", assets=[f"lib/net10.0/{name}.dll"], dependencies=[],
                       publication=False, sha256=parity.sha256(source.read_bytes()).hexdigest(),
                       schema=1, checks=release.report.candidate_checks(),
                       **release.report.candidate_locations(name, version, commit),
                       **vars(release.profiles.load(route.manifest(), commit)[name]))
            folder = root / "release"
            digest = release.prepare(feed, folder, [row], route.VC, version, "github-release", commit, [])
            candidate = folder / "packages" / source.name
            with patch.object(parity, "OUT", root), patch.object(
                    parity, "BASELINE", parity.sha256(baseline.read_bytes()).hexdigest()):
                with self.assertRaisesRegex(ValueError, "digest"):
                    parity.verify(baseline, (folder, "0" * 64))
                run.assert_not_called()

                def verified_output(data):
                    (root / source.name).write_bytes(data)
                    evidence = dict(package=name, version=version, commit=commit, status="passed",
                                    api_baseline=str(baseline), package_sha256=parity.sha256(data).hexdigest())
                    (root / "verification.json").write_text(json.dumps(evidence))
                    (root / "quality-probe.json").write_text(json.dumps(evidence))
                    (root / "coverage-summary.json").write_text(json.dumps(dict(status="measured", commit=commit)))

                verified_output(candidate.read_bytes())
                with patch("builtins.print"):
                    parity.verify(baseline, (folder, digest))
                run.assert_any_call("eng/validate.py", "--baseline", baseline, "--release-package", candidate)
                verified_output(b"another package")
                with self.assertRaisesRegex(ValueError, "identity"):
                    parity.verify(baseline, (folder, digest))
