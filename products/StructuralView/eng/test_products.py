"""Exercise the reviewed scope and recovery without writing to a registry."""
from contextlib import redirect_stdout
from io import StringIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import patch

from package_set import INVARIANTS, NAME, release_digest
import products as p
from quality import publication
import test_product_evidence as fixture
import verify_nuget as nuget

ROOT = Path(__file__).resolve().parents[1]
RAW = (ROOT / p.MARKER).read_text(encoding="utf-8")
PROPS = """<Project><PropertyGroup><Version>1.2.3</Version>
<InvariantsVersion>1.1.0</InvariantsVersion></PropertyGroup></Project>"""


def manifest():
    data = json.loads(RAW)
    data["products"][p.SV]["invariantsMinimum"] = fixture.MINIMUM
    return data


class Products(TestCase):
    def test_current_products(self):
        sv, inv = [p.read(ROOT, name) for name in (p.SV, p.INV)]
        self.assertEqual(len(sv.packages), 6)
        self.assertNotIn(INVARIANTS, sv.packages)
        self.assertEqual(inv.packages, (INVARIANTS,))
        self.assertIsNone(inv.minimum)
        self.assertEqual(p.parse(json.dumps(manifest()), PROPS, p.SV).tag, "structuralview/v1.2.3")
        self.assertEqual(p.parse(json.dumps(manifest()), PROPS, p.INV).tag, "invariants/v1.1.0")

    def test_scope_floor_and_version(self):
        for item in (dict(tagPrefix="v"), dict(packages=[NAME]), dict(extra="new"),
                     dict(invariantsMinimum="1.0.0-preview"), dict(invariantsMinimum="0.4.0")):
            data = manifest()
            data["products"][p.SV].update(item)
            with self.subTest(item=item), self.assertRaises(ValueError):
                p.parse(json.dumps(data), PROPS, p.SV)
        with self.assertRaises(ValueError):
            p.parse('{"schema":1,"schema":1}', PROPS, p.INV)
        for version in ("01.0.0", "1.0.0-beta", "1", ""):
            with self.subTest(version=version), self.assertRaises(ValueError):
                p.parse(json.dumps(manifest()), PROPS.replace("1.2.3", version), p.SV)

    def test_prerelease_versions_can_be_planned_but_not_sent_by_legacy_route(self):
        data = manifest()
        data["products"][p.SV]["invariantsMinimum"] = "1.0.0-alpha.1"
        props = PROPS.replace("1.2.3", "1.2.3-beta.1").replace("1.1.0", "1.1.0-rc.1")
        self.assertEqual(p.parse(json.dumps(data), props, p.SV).version, "1.2.3-beta.1")
        self.assertEqual(p.parse(json.dumps(data), props, p.INV).version, "1.1.0-rc.1")
        with self.assertRaises(ValueError):
            p.parse(json.dumps(data), PROPS, p.SV)
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "eng").mkdir()
            (root / p.MARKER).write_text(json.dumps(data))
            (root / "Directory.Build.props").write_text(props)
            with self.assertRaises(ValueError):
                p.read(root, p.SV, tag="structuralview/v1.2.3-beta.1")

    def test_tag_selection(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "eng").mkdir()
            (root / p.MARKER).write_text(json.dumps(manifest()))
            build = root / "Directory.Build.props"
            build.write_text(PROPS)
            for tag in ("v1.2.3", "structuralview/v1.2.4", "invariants/v1.2.3"):
                with self.assertRaises(ValueError):
                    p.read(root, p.SV, tag=tag)
            build.write_text(PROPS.replace("1.1.0", "0.4.0"))
            with self.assertRaises(ValueError):
                p.read(root, p.INV, tag="invariants/v0.4.0")

    def test_recovery_rechecks_originals_and_queues_only_missing_packages(self):
        case = fixture.ReleaseEvidence()
        self.addCleanup(case.doCleanups)
        case.setUp()
        v = fixture.VERSION
        hashes = {f"{n}.{v}.nupkg": next(a["digest"][7:] for a in case.release["assets"]
                                      if a["name"] == f"{n}.{v}.nupkg") for n in p.GROUPS[p.SV]}
        digest = release_digest(hashes)
        item = case.release
        item.update(target_commitish=fixture.SHA, draft=False, prerelease=False, published_at="now",
                    html_url=fixture.REPOSITORY + "/releases/tag/" + item["tag_name"])
        item["body"] += f"**SHA-256** `{digest}`\n"
        pending = case.root / "pending"
        markers = "\n".join(("eng/package_set.py", publication.MARKER, p.MARKER))

        def download(url):
            if "/releases/tags/" in url:
                return json.dumps(item)
            return case.download(url)

        def git(args, **kwargs):
            return {"rev-parse": fixture.SHA, "ls-tree": markers,
                    "show": json.dumps(manifest()) if args[-1].endswith(p.MARKER) else PROPS}[args[1]]

        with patch.object(nuget, "download", download), patch("subprocess.check_output", git), \
                patch("subprocess.run"), patch.object(nuget, "released_floor") as floor, \
                patch.object(nuget, "check_published") as status, redirect_stdout(StringIO()):
            status.side_effect = [True, True, False, False, False, False]
            nuget.check_nuget(ROOT, v, digest, False, pending, product=p.SV)
            self.assertEqual(floor.call_args.args[1], fixture.MINIMUM)
            self.assertEqual(pending.read_text(), "".join(
                f"{n} {hashes[f'{n}.{v}.nupkg']}\n" for n in p.GROUPS[p.SV][2:]))
            pending.unlink()
            with self.assertRaises(ValueError):
                nuget.check_nuget(ROOT, v, digest, False, pending)
            status.side_effect = [True, ValueError("divergent signed package")]
            with self.assertRaisesRegex(ValueError, "divergent"):
                nuget.check_nuget(ROOT, v, digest, False, pending, product=p.SV)
            self.assertFalse(pending.exists())
            status.side_effect = [False]
            with self.assertRaisesRegex(ValueError, "missing from NuGet"):
                nuget.check_nuget(ROOT, v, digest, True, product=p.SV, signatures_only=True)
            self.assertTrue(status.call_args.kwargs["preflight"])
            status.side_effect = [True] * 6
            nuget.check_nuget(ROOT, v, digest, True, product=p.SV, signatures_only=True)
