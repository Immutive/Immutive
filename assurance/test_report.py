"""Synthetic archives exercise bookkeeping only. These are not .NET build results."""
from hashlib import sha256
import json
from pathlib import Path
import re
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile
from xml.etree import ElementTree as ET

if __package__:
    from . import report
else:
    import report

r = report.route
COMMIT = "a" * 64


def sample(feed, commit=COMMIT):
    feed.mkdir(exist_ok=True)
    floor = r.read(r.ROOT / r.SV_ROOT / "eng/products.json")[r.SV]["invariantsMinimum"]
    for key, product in r.manifest().items():
        props = ET.parse(r.ROOT / product["root"] / "Directory.Build.props")
        field = {r.INV: "InvariantsVersion", r.STATE_MACHINES: "StateMachinesVersion"}.get(key, "Version")
        ver = props.findtext("PropertyGroup/" + field)
        for name in product["packages"]:
            tfm = "net10.0-windows7.0" if name.endswith((".Wpf", ".WinForms")) else "net10.0"
            path = (f"analyzers/dotnet/cs/{name}.Analyzers" if key in (r.IMM, r.PURITY) else f"lib/{tfm}/{name}")
            deps = "".join(f'<dependency id="{d}" version="{floor if d == r.INV_ID else ver}"/>'
                           for d in sorted(r.EXPECTED[name]))
            with ZipFile(feed / f"{name}.{ver}.nupkg", "w") as z:
                z.writestr(path + ".dll", b"MZsample")
                z.writestr(name + ".nuspec", f"""<package xmlns="urn:test"><metadata>
                  <id>{name}</id><version>{ver}</version>
                  <license type="expression">MIT</license>
                  <repository url="{r.REPOSITORY}" commit="{commit}"/>{deps}
                </metadata></package>""")


class Quality(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.feed, self.out = (Path(temp.name) / n for n in ("feed", "site"))
        sample(self.feed)

    def build(self):
        report.execute("build", self.feed, self.out, COMMIT)

    def verify(self):
        report.execute("verify", self.feed, self.out, COMMIT)

    def test_inventory(self):
        self.build()
        self.verify()
        index = json.loads((self.out / "index.json").read_bytes())
        self.assertFalse(index["publication"])
        self.assertEqual(set(r.EXPECTED), {p["id"] for p in index["packages"]})
        self.assertEqual(3, len(index["history"]))
        for row in index["packages"]:
            self.assertEqual("candidate", row["stage"])
            detail = json.loads((self.out / row["json"]).read_bytes())
            self.assertEqual(detail["checks"], {
                "package_identity": "pass", "assemblies_present": "pass", "dependency_scope": "pass",
                "contracts": "unverified", "coverage": "unverified", "performance": "unverified",
                "compatibility": "unverified", "adoption_cost": "unverified",
                "published_signature": "not-applicable",
            })
            data = self.feed / f"{row['id']}.{row['version']}.nupkg"
            self.assertEqual(sha256(data.read_bytes()).hexdigest(), detail["sha256"])
            self.assertTrue((self.out / row["report"]).is_file())
            if row["id"] == r.COLL:
                published, = detail["history"]
                self.assertEqual(published["stage"], "published-record")
                self.assertNotEqual(published["sha256"], detail["sha256"])
        for path in self.out.rglob("*.html"):
            for link in re.findall('href="([^"]+)"', path.read_text(encoding="utf-8")):
                if not link.startswith("https://"):
                    self.assertTrue((path.parent / link).is_file(), link)

    def test_core_and_blazor_reports_identify_their_own_examples(self):
        self.build()
        index = json.loads((self.out / "index.json").read_bytes())
        reports = {p["id"]: p for p in index["packages"]}
        core = json.loads((self.out / reports[r.CORE]["json"]).read_bytes())
        self.assertTrue(core["reference_source"].endswith("/tests/StructuralView.Acceptance"))
        for term in ("生成器", "generator"):
            self.assertNotIn(term, core["scope"].lower())
            self.assertIn(term, core["pending"].lower())

        row = reports[r.CORE + ".Blazor"]
        detail = json.loads((self.out / row["json"]).read_bytes())
        example = f"{r.SV_ROOT}/eng/BlazorModes"
        url = f"{r.REPOSITORY}/tree/{COMMIT}/{example}"
        self.assertEqual(url, detail["reference_source"])
        self.assertIn(f'href="{url}"', (self.out / row["report"]).read_text(encoding="utf-8"))
        client = r.ROOT / example / "Client/Client.csproj"
        references = {(client.parent / ref.get("Include")).resolve()
                      for ref in ET.parse(client).findall(".//ProjectReference")}
        self.assertIn(r.ROOT / r.SV_ROOT / "src/StructuralView.Blazor/StructuralView.Blazor.csproj", references)

    def test_standalone_report_separates_check_results(self):
        self.build()
        detail = next(self.out.rglob("report.json"))
        page = detail.with_name("index.html").read_text(encoding="utf-8")
        for key in ("--ink:", "--blue:", 'scope="row"', "Checked", "Unverified", "Not applicable",
                    json.loads(detail.read_bytes())["sha256"]):
            self.assertIn(key, page)
        self.assertNotIn('rel="stylesheet"', page)
        self.assertNotIn("<script", page)
        self.assertIn('scope="col"', (self.out / "index.html").read_text(encoding="utf-8"))

    def test_missing_history(self):
        with patch.object(report, "read", return_value=report.read("history.json")[:-1]), \
                self.assertRaisesRegex(ValueError, "Missing previously captured evidence"):
            self.build()

    def test_invalid_profiles_stop_before_packing(self):
        profiles = report.profiles
        source = self.feed.parent / "profiles.json"
        data = json.loads(profiles.SOURCE.read_bytes())
        missing = {k: v for k, v in data.items() if k != r.COLL}
        path, scope, pending = data[r.COLL]
        cases = {"missing": missing, "extra": dict(data, extra=data[r.COLL]),
                 "wrong ID": dict(missing, other=data[r.COLL]), "array": []}
        for fields in ("abc", [path, scope], [path, scope, pending, ""], [path, None, pending],
                       [path, scope, " "], [False, scope, pending], ["ValueCollections/missing", scope, pending],
                       [data[r.INV_ID][0], scope, pending], ["ValueCollections/../StructuralView", scope, pending],
                       ["ValueCollections/tests/./", scope, pending]):
            cases[str(fields)] = data | {r.COLL: fields}
        with patch.object(profiles, "SOURCE", source), patch.object(report.inventory, "packed") as pack:
            for reason, invalid in cases.items():
                source.write_bytes(report.encode(invalid))
                with self.subTest(reason=reason), self.assertRaises(ValueError):
                    self.build()
            source.write_text('{"duplicate": [], "duplicate": []}', encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Duplicate JSON key"):
                self.build()
            pack.assert_not_called()
        self.assertFalse(self.out.exists())

    def test_new_package_uses_the_same_inventory_and_detail(self):
        products = r.manifest()
        name = r.CORE + ".Sample"
        products[r.SV]["packages"].append(name)
        source = self.feed.parent / "profiles.json"
        data = json.loads(report.profiles.SOURCE.read_bytes())
        data[name] = [data[r.CORE][0], "新規 / Sample <scope>", "未確認 / A & B"]
        source.write_bytes(report.encode(data))
        with patch.object(report.profiles, "SOURCE", source), patch.object(r, "manifest", return_value=products), \
                patch.dict(r.EXPECTED, {name: {r.CORE}}):
            sample(self.feed)
            self.build()
            self.verify()
        index = json.loads((self.out / "index.json").read_bytes())
        self.assertEqual(13, len(index["packages"]))
        row, = [p for p in index["packages"] if p["id"] == name]
        detail = json.loads((self.out / row["json"]).read_bytes())
        self.assertEqual(data[name][1:], [detail["scope"], detail["pending"]])
        self.assertEqual(report.candidate_checks(), detail["checks"])
        self.assertEqual([], detail["history"])
        for page in ("index.html", row["report"]):
            self.assertIn("Sample &lt;scope&gt;", (self.out / page).read_text(encoding="utf-8"))
        self.assertIn("A &amp; B", (self.out / row["report"]).read_text(encoding="utf-8"))

    def test_missing_package(self):
        next(self.feed.iterdir()).unlink()
        with self.assertRaisesRegex(ValueError, "Missing"):
            self.build()

    def test_foreign_version(self):
        (self.feed / "Immutive.Immutability.9.9.9.nupkg").touch()
        with self.assertRaisesRegex(ValueError, "Unexpected feed"):
            self.build()

    def test_wrong_commit(self):
        with self.assertRaisesRegex(ValueError, "source"):
            report.render(self.feed, "b" * 64)

    def test_mutated_package_bytes(self):
        self.build()
        with ZipFile(next(self.feed.iterdir()), "a") as z:
            z.writestr("sample.txt", "Different bytes")
        with self.assertRaises(ValueError):
            self.verify()

    def test_missing_html(self):
        self.build()
        next(self.out.rglob("*.html")).unlink()
        with self.assertRaisesRegex(ValueError, "Missing report"):
            self.verify()

    def test_no_promotion(self):
        self.build()
        path = self.out / "index.json"
        path.write_bytes(path.read_bytes().replace(b'"publication": false', b'"publication": true'))
        with self.assertRaises(ValueError):
            self.verify()
        with self.assertRaisesRegex(ValueError, "empty output"):
            self.build()

    def test_duplicate_assembly(self):
        with ZipFile(next(self.feed.iterdir()), "a") as z:
            z.writestr(z.namelist()[0].upper(), b"MZ")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.build()


if __name__ == "__main__":
    unittest.main()
