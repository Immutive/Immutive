from hashlib import sha256
from pathlib import Path
import json
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from quality import publication as pub, report
from quality.invariants import PAIRS, edit_model, source, summarize

VERSION = "1.0.0"
SHA = "2" * 64
RUN = pub.REPO + "/actions/runs/123456"
NAME = pub.PACKAGE


class InvariantsPublication(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.pkg = self.root / f"{NAME}.{VERSION}.nupkg"
        with ZipFile(self.pkg, "w") as z:
            z.writestr(NAME + ".nuspec", f'<package><metadata><id>{NAME}</id><version>{VERSION}</version>'
                       f'<repository commit="{SHA}"/></metadata></package>')
        self.history = pub.HERE / "history.json"
        self.policy = pub.HERE / "policy.json"
        self.out = self.root / "reports"
        self.expected = (NAME, VERSION, SHA)
        self.data = report.read_json(self.history)["entries"][0]["report"]
        for key in ("stage", "package_bytes"):
            del self.data[key]
        self.data.update(version=VERSION, commit=SHA, package_sha256=sha256(self.pkg.read_bytes()).hexdigest())
        self.data["coverage"] = [dict(component="runtime-" + tfm, lines=[3, 4], branches=[1, 2])
                                 for tfm in ("net10.0", "net11.0")]
        self.samples = {kind: [dict(hand=1.0, generated=1.5) for _ in range(PAIRS)]
                        for kind in ("rebuild", "unchanged", "model", "unrelated")}
        self.data["metrics"] = [m for m in self.data["metrics"] if m["unit"] in ("files", "B")]
        for kind, pairs in self.samples.items():
            for name, value, unit in summarize(pairs):
                key = name if kind == "rebuild" else kind + "_" + name
                self.data["metrics"].append(dict(name=key, value=value, unit=unit))
        self.source = self.root / "source.json"
        self.source.write_text(report.encode(self.data), encoding="utf-8")
        report.run("build", self.source, self.pkg, self.out, self.expected)
        report.bundle(self.source, self.pkg, self.out, self.expected, self.policy, self.history, RUN)
        self.raw = pub.write_record(self.out, VERSION, RUN, self.samples).read_bytes()

    def test_incremental_metrics_need_their_own_baseline(self):
        # Reproduce the first two runs even after later evidence is approved in this repository.
        baseline = report.read_json(self.history)
        baseline["entries"] = baseline["entries"][:2]
        policy = report.read_json(self.policy)
        current = json.loads(self.raw)["report"]
        results = report.compare(current, policy, baseline, RUN)["metrics"]
        by_name = {m["name"]: m for m in results}
        for kind in ("unchanged", "model", "unrelated"):
            self.assertEqual(by_name[kind + "_paired_build_ratio"]["status"], "no-baseline")
        self.assertEqual(by_name["paired_build_ratio"]["status"], "review")
        baseline["entries"].append(dict(profile=policy["profile"], report=current, run=RUN))
        revised = report.compare(current, policy, baseline, RUN + "1")
        self.assertEqual((revised["baseline"], revised["status"]), (RUN, "ok"))

    def test_replay_and_versioned_page_require_the_exact_record(self):
        target = self.root / "replay"
        pub.replay(target, self.pkg, VERSION, SHA, self.raw, self.policy, self.history)
        pub.install_site(target / "site", self.root / "website", VERSION, SHA, [NAME])
        page = self.root / "website/quality/invariants/report.html"
        self.assertIn(SHA, page.read_text(encoding="utf-8"))
        for version, commit, names in (("next", SHA, [NAME]), (VERSION, SHA, []),
                                       ("1.0.1", SHA, [NAME]), (VERSION, "e" * 64, [NAME])):
            self.assertRaises(ValueError, pub.install_site, target / "site", self.root, version, commit, names)
        for key in ("comparison", "reproduce", "run"):
            data = json.loads(self.raw)
            data[key] = "local"
            self.assertRaises(ValueError, pub.replay, target, self.pkg, VERSION, SHA,
                              report.encode(data).encode(), self.policy, self.history)
        self.pkg.write_bytes(self.pkg.read_bytes() + b"other")
        self.assertRaisesRegex(ValueError, "digest", pub.replay, target, self.pkg, VERSION, SHA,
                               self.raw, self.policy, self.history)

    def test_missing_coverage_or_inconsistent_build_samples_block_publication(self):
        for field in ("coverage", "metrics"):
            record = json.loads(self.raw)["report"]
            record[field].pop()
            self.assertRaises(ValueError, pub.check_measurements, record, self.samples)
        for kind in self.samples:
            data = json.loads(self.raw)
            data["samples_ms"][kind][0]["generated"] *= 2
            self.assertRaisesRegex(ValueError, "build measurement", pub.replay,
                                   self.root / "replay", self.pkg, VERSION, SHA,
                                   report.encode(data).encode(), self.policy, self.history)

    def test_release_requires_one_digest_bound_asset(self):
        name = pub.filename(VERSION)
        digest = sha256(self.raw).hexdigest()
        asset = dict(name=name, digest="sha256:" + digest, state="uploaded",
                     browser_download_url=pub.REPO + "/releases/download/v" + VERSION + "/" + name)
        package = dict(name=self.pkg.name)
        release = dict(assets=[package, asset], body=f"**Invariants quality SHA-256** `{digest}`")
        updated, raw = pub.separate(release, VERSION, lambda url: self.raw)
        self.assertEqual(updated["assets"], [package])
        self.assertEqual(raw, self.raw)
        for invalid in (dict(release, body=""), dict(release, assets=[package]),
                        dict(release, assets=[asset, asset]), dict(release, assets=[dict(asset, state="missing")]),
                        dict(release, assets=[dict(asset, browser_download_url="other")])):
            self.assertRaises(ValueError, pub.separate, invalid, VERSION, lambda url: self.raw)
        self.assertRaises(ValueError, pub.separate, release, VERSION, lambda url: self.raw + b" ")

    def test_pr_base_history_cannot_be_rewritten(self):
        old = report.read_json(self.history)
        old["entries"][0]["report"]["package_bytes"] += 1
        with patch("subprocess.check_output", side_effect=[pub.HISTORY, report.encode(old).encode()]):
            self.assertRaisesRegex(ValueError, "append-only", pub.check_history, SHA)

    def test_base_and_tag_read_the_products_own_quality_files(self):
        # A same-named history at the repository root must not shadow the product.
        root = self.root / "products/StructuralView"
        folder = root / "eng/quality"
        folder.mkdir(parents=True)
        (self.root / "eng/quality").mkdir(parents=True)
        for name in (pub.MARKER, pub.HISTORY):
            (self.root / name).write_text("{}", encoding="utf-8")
            (root / name).write_bytes((pub.HERE / Path(name).name).read_bytes())
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)
        subprocess.run(["git", "add", "eng", "products"], cwd=self.root, check=True)
        base = subprocess.check_output(["git", "write-tree"], cwd=self.root, text=True).strip()
        with patch.object(pub, "HERE", folder):
            pub.check_history(base)
            (root / pub.HISTORY).write_text('{"schema":1,"entries":[]}', encoding="utf-8")
            self.assertRaisesRegex(ValueError, "append-only", pub.check_history, base)
        with patch.object(pub, "replay"):
            pub.from_tag(root, self.out, self.pkg.read_bytes(), VERSION, base, b"")
        for name in (self.policy, self.history):
            self.assertEqual((self.out / name.name).read_text(encoding="utf-8"), name.read_text(encoding="utf-8"))

    def test_single_model_edit_keeps_the_other_39_models_and_assertions(self):
        original = source()
        changed = edit_model(original)
        self.assertEqual(1, changed.count("public int Items { get; }"))
        self.assertEqual(39, changed.count("public int Count { get; }"))
        self.assertEqual(40, changed.count("bad.Count != 1"))
        self.assertIn("End, Items) =", changed)
        self.assertIn("equal.Items", changed)
        self.assertEqual(original.split("class Window01")[1], changed.split("class Window01")[1])
