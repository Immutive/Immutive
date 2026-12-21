from hashlib import sha256
from pathlib import Path
import tempfile
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from check_repository import check_project, check_project_list, parse_version
from check_rebuild import compare
from verify_distribution import verify_terms


class QualityGuardTests(unittest.TestCase):
    def test_mit_text(self):
        # https://api.github.com/licenses/mit の本文で年と名義を 2026 Immutive に置換したもの。
        path = Path(__file__).resolve().parents[1] / "LICENSE"
        self.assertEqual(sha256(path.read_bytes()).hexdigest(),
                         "fa041e6b41a389f2f8ea1c51031a75259b35a6deff8cc6a877fb92fe532cc5c2")

    def test_package_terms(self):
        def inspect(fields):
            verify_terms(ET.fromstring(f'<package xmlns="urn:nuspec"><metadata>{fields}</metadata></package>'))

        license_tag = '<license type="expression">MIT</license>'
        url = "<licenseUrl>https://licenses.nuget.org/MIT</licenseUrl>"
        holder = "<copyright>Copyright (c) 2026 Immutive</copyright>"
        approved = license_tag + url + holder
        optional = "<requireLicenseAcceptance>false</requireLicenseAcceptance>"
        inspect(approved)
        inspect(license_tag + holder)
        inspect(approved + optional)
        for fields in ("", url + holder, license_tag + url,
                       approved.replace(">MIT<", ">Apache-2.0<"),
                       approved.replace("expression", "file"), approved.replace("Immutive", "Other"),
                       approved.replace("licenses.nuget.org", "example.org"),
                       approved + license_tag, approved + holder, approved + url,
                       approved + "<requireLicenseAcceptance>true</requireLicenseAcceptance>",
                       approved + optional * 2):
            with self.subTest(fields=fields), self.assertRaisesRegex(RuntimeError, "利用条件"):
                inspect(fields)

    def test_only_competitors_is_built_separately(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            normal = root / "benchmarks/Regression/Regression.csproj"
            manual = root / "benchmarks/Competitors/Competitors.csproj"
            normal.parent.mkdir(parents=True)
            normal.touch()
            with self.assertRaisesRegex(ValueError, "Competitors"):
                check_project_list(root, [normal])
            manual.parent.mkdir()
            manual.touch()
            check_project_list(root, [normal])
            with self.assertRaisesRegex(ValueError, "Competitors"):
                check_project_list(root, [normal, manual])
            with self.assertRaisesRegex(ValueError, "Regression"):
                check_project_list(root, [])

    def test_release_version(self):
        for text in ("0.2.0", "1.23.4", "0.3.0-alpha.1"):
            self.assertEqual(tuple(map(int, text.split("-")[0].split("."))), parse_version(text))
        for text in ("01.2.3", "v1.2.3", "1.2.3-", "1.2.3-alpha..1", "1.2.3-beta.01", "1.2"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                parse_version(text)

    def test_runtime_references_and_warning_overrides(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "Library.csproj"
            for node in ('<PackageReference Include="Test.Tools" />', '<ProjectReference Include="Tests.csproj" />',
                         '<NoWarn>CS1591</NoWarn>', '<WarningsNotAsErrors>CS1591</WarningsNotAsErrors>',
                         '<TreatWarningsAsErrors>false</TreatWarningsAsErrors>'):
                path.write_text(f"<Project><ItemGroup>{node}</ItemGroup></Project>", encoding="utf-8")
                with self.subTest(node=node), self.assertRaises(ValueError):
                    check_project(path, product=True)

    def test_rebuild_compares_payload_without_zip_metadata(self):
        with tempfile.TemporaryDirectory() as folder:
            a, b = [Path(folder) / name for name in ("a.zip", "b.zip")]
            def write(path, code, license_text=b"MIT"):
                with ZipFile(path, "w") as archive:
                    archive.writestr("lib/net10.0/Library.dll", code)
                    archive.writestr("LICENSE", license_text)
                    archive.writestr("_rels/.rels", path.name)
            write(a, b"code")
            write(b, b"code")
            compare(a, b)
            write(b, b"other")
            with self.assertRaisesRegex(ValueError, "Library.dll"):
                compare(a, b)
            write(b, b"code", b"other")
            with self.assertRaisesRegex(ValueError, "LICENSE"):
                compare(a, b)
