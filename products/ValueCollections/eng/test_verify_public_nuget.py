import json
from pathlib import Path
import tempfile
import unittest
from urllib.error import HTTPError
import zipfile

from verify_public_nuget import check_available, compare_packages, resources, verify_owner, wait_published

BASE = "https://example.test/base"
SEARCH = "https://example.test/search"


class PublicNuGetTests(unittest.TestCase):
    def test_resource_index_and_https(self):
        index = {"resources": [{"@type": "PackageBaseAddress/3.0.0", "@id": BASE},
                               {"@type": "SearchQueryService", "@id": SEARCH}]}
        self.assertEqual(resources(index), (BASE, SEARCH))
        with self.assertRaises(ValueError):
            resources({"resources": [{"@type": "SearchQueryService", "@id": SEARCH}]})

    def test_owner_is_not_nuspec_author(self):
        verify_owner({"owners": "Immutive"})
        verify_owner({"owners": ["immutive"]})
        for entry in ({}, {"authors": ["Immutive"]}, {"owners": ["P-tan"]},
                      {"owners": ["Immutive", "P-tan"]}):
            with self.subTest(entry=entry), self.assertRaises(ValueError):
                verify_owner(entry)

    def test_available_new_id(self):
        def missing(url):
            raise HTTPError(url, 404, "Not Found", None, None)
        check_available(BASE, SEARCH, "1.0.1", missing)

    def test_duplicate_is_failure_and_existing_owner_checked(self):
        def load(url):
            if url.startswith(BASE):
                return b'{"versions":["1.0.0"]}'
            return b'{"data":[{"id":"Immutive.ValueCollections","owners":["Immutive"]}]}'
        check_available(BASE, SEARCH, "1.0.1", load)
        with self.assertRaisesRegex(ValueError, "already exists"):
            check_available(BASE, SEARCH, "1.0.0", load)

    def test_exact_contents_except_signature(self):
        with tempfile.TemporaryDirectory() as root:
            a, b = Path(root) / "a.nupkg", Path(root) / "b.nupkg"
            with zipfile.ZipFile(a, "w") as z:
                z.writestr("lib/assembly.dll", b"payload")
            for data, signed in [(b"payload", True), (b"tampered", True), (b"payload", False)]:
                with zipfile.ZipFile(b, "w") as z:
                    z.writestr("lib/assembly.dll", data)
                    if signed:
                        z.writestr(".signature.p7s", b"signature")
                if signed and data == b"payload":
                    compare_packages(a, b)
                else:
                    with self.assertRaises(ValueError):
                        compare_packages(a, b)

    def test_wait_for_index_then_download_exact_version(self):
        queries = []
        def load(url):
            queries.append(url)
            if url.startswith(SEARCH):
                data = [] if len(queries) == 1 else [{"id": "Immutive.ValueCollections", "owners": ["Immutive"],
                                                      "versions": [{"version": "1.0.1"}]}]
                return json.dumps({"data": data}).encode()
            self.assertEqual(url, BASE + "/immutive.valuecollections/1.0.1/immutive.valuecollections.1.0.1.nupkg")
            return b"public archive"
        with tempfile.TemporaryDirectory() as root:
            target = Path(root) / "package.nupkg"
            wait_published(BASE, SEARCH, "1.0.1", target, load, lambda _: None)
            self.assertEqual(target.read_bytes(), b"public archive")
        self.assertEqual(len(queries), 3)


if __name__ == "__main__":
    unittest.main()
