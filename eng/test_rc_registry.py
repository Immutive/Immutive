import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import MagicMock, patch
from urllib.error import HTTPError

if __package__:
    from .rc_registry import Registry, API, FEED
else:
    from rc_registry import Registry, API, FEED

PACKAGE = "Immutive.StructuralView"
REPO = "Immutive/StructuralView"


def response(raw, status=200):
    obj = MagicMock()
    obj.__enter__.return_value = obj
    obj.read.return_value = raw if isinstance(raw, bytes) else json.dumps(raw).encode()
    obj.status = status
    return obj


class RegistryTests(unittest.TestCase):
    def setUp(self):
        self.client = Registry("example-token", "actor", REPO)
        self.client._http = MagicMock()
        self.request = self.client._http.open
        self.meta = dict(name=PACKAGE.lower(), package_type="nuget", visibility="private",
                         repository={"full_name": REPO.lower()}, owner={"login": "Immutive"}, version_count=101)
        self.rows = [dict(id=i, name=f"1.0.0-rc.{i}", created_at="2026-12-22T00:00:00Z") for i in range(1, 102)]

    def test_private_repository_all_pages(self):
        self.request.side_effect = [response(self.meta), response(self.rows[:100]), response(self.rows[100:])]
        self.assertEqual(self.client.listing(PACKAGE), self.rows)
        self.assertTrue(self.request.call_args.args[0].full_url.endswith("per_page=100&page=2"))

    def test_reject_wrong_owner_scope_and_missing_versions(self):
        for change in (dict(name="Other"), dict(visibility="public"), dict(repository=None),
                       dict(owner={"login": "other"}), dict(package_type="npm"), dict(version_count=True), {}):
            self.request.side_effect = [response(self.meta | change), response(self.rows[:99])]
            with self.assertRaises(ValueError):
                self.client.listing(PACKAGE, missing_ok=True)

    def test_missing_only_explicitly(self):
        self.request.side_effect = HTTPError(API, 404, "missing", {}, None)
        self.assertEqual([], self.client.listing(PACKAGE, missing_ok=True))
        with self.assertRaises(HTTPError):
            self.client.listing(PACKAGE)
        self.request.side_effect = HTTPError(API, 403, "denied", {}, None)
        with self.assertRaises(HTTPError):
            self.client.listing(PACKAGE, missing_ok=True)

    def test_storage_redirect_has_no_credentials(self):
        service = {"@type": "PackageBaseAddress/3.0.0", "@id": FEED.replace("index.json", "download/")}
        redirect = HTTPError(FEED, 302, "redirect", {"Location": "https://assets.githubusercontent.com/file"}, None)
        self.request.side_effect = [response(dict(resources=[service])), redirect, response(b"original")]
        self.assertEqual(self.client.fetch(PACKAGE, "1.0.0-rc.1"), b"original")
        calls = self.request.call_args_list
        self.assertTrue(calls[1].args[0].get_header("Authorization").startswith("Basic "))
        self.assertFalse(calls[2].args[0].has_header("Authorization"))
        service["@id"] = "https://nuget.pkg.github.com/Other/download"
        self.request.side_effect = [response(dict(resources=[service]))]
        with self.assertRaises(ValueError):
            self.client.fetch(PACKAGE, "1.0.0-rc.1")

    def test_delete_only_specific_version(self):
        self.request.return_value = response(b"", 204)
        self.client.delete(PACKAGE, 32)
        req = self.request.call_args.args[0]
        self.assertEqual((req.get_method(), req.full_url), ("DELETE", API + PACKAGE + "/versions/32"))
        for invalid in (True, -1, 0, "../"):
            with self.assertRaises(ValueError):
                self.client.delete(PACKAGE, invalid)
        self.request.assert_called_once()

    def test_push_is_scoped_and_secret_not_in_arguments(self):
        def push(args, cwd, env, **kwargs):
            self.assertNotIn("example-token", str(args))
            config = (Path(cwd) / "NuGet.Config").read_text()
            self.assertIn(FEED, config)
            self.assertNotIn("nuget.org", config)
            self.assertIn("example-token", env["NuGetPackageSourceCredentials_Immutive"])
            self.assertEqual(args[args.index("--source") + 1], "Immutive")
            return MagicMock(returncode=1)

        with TemporaryDirectory() as tmp, patch.object(self.client._http, "execute", side_effect=push):
            package = Path(tmp) / "sample.nupkg"
            package.touch()
            with self.assertRaisesRegex(RuntimeError, "push failed"):
                self.client.push(package)


    def test_disconnected_by_default(self):
        offline = Registry("example-token", "actor", REPO)
        with self.assertRaisesRegex(RuntimeError, "transport disabled"):
            offline.listing(PACKAGE)
        with self.assertRaisesRegex(RuntimeError, "transport disabled"):
            offline.delete(PACKAGE, 32)
        with TemporaryDirectory() as tmp:
            package = Path(tmp) / "sample.nupkg"
            package.touch()
            with self.assertRaisesRegex(RuntimeError, "upload disabled"):
                offline.push(package)
