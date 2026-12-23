"""Offline GitHub Packages protocol checks. There is no network or subprocess transport."""
import base64
import json
from pathlib import Path
import re
from tempfile import TemporaryDirectory
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import Request

FEED = "https://nuget.pkg.github.com/Immutive/index.json"
API = "https://api.github.com/orgs/Immutive/packages/nuget/"


class Offline:
    def open(self, *args, **kwargs):
        raise RuntimeError("Registry transport disabled")

    def execute(self, *args, **kwargs):
        raise RuntimeError("Package upload disabled")


def _path(package):
    if not isinstance(package, str) or not re.fullmatch(r"Immutive(?:\.[A-Za-z0-9_-]+)+", package, re.I | re.ASCII):
        raise ValueError("Invalid Immutive package ID")
    return API + package


class Registry:
    def __init__(self, token, actor, repo):
        if (repo not in ("Immutive/StructuralView", "Immutive/ValueCollections")
                or not re.fullmatch(r"[a-zA-Z0-9_.-]+(?:\[bot\])?", actor)
                or not token or not re.fullmatch(r"[a-zA-Z0-9_.-]+", token)):
            raise ValueError("Invalid registry context")
        self.repo = repo
        self.actor = actor
        self._token = token
        self._http = Offline()

    def _get(self, url, *, method="GET", blob=False):
        if url.startswith(API):
            headers = {"Authorization": "Bearer " + self._token, "Accept": "application/vnd.github+json"}
        elif url.startswith("https://nuget.pkg.github.com/"):
            value = base64.b64encode(f"{self.actor}:{self._token}".encode()).decode()
            headers = {"Authorization": "Basic " + value}
        else:
            raise ValueError("Unexpected package service")
        try:
            with self._http.open(Request(url, headers=headers, method=method), timeout=60) as response:
                if response.status != (204 if method == "DELETE" else 200):
                    raise ValueError("Unexpected registry status")
                return response.read()
        except HTTPError as error:
            if not blob or error.code not in (301, 302, 303, 307, 308):
                raise
            location = error.headers.get("Location", "")
        # A signed storage URL never receives the GitHub credentials. No additional redirects.
        destination = urlsplit(location)
        if (destination.scheme != "https" or destination.username is not None
                or destination.port not in (None, 443)
                or not (destination.hostname or "").endswith((".githubusercontent.com", ".blob.core.windows.net", ".amazonaws.com"))):
            raise ValueError("Unexpected package storage host")
        try:
            with self._http.open(Request(location), timeout=60) as response:
                if response.status != 200:
                    raise ValueError("Unexpected storage status")
                return response.read()
        except OSError:
            raise RuntimeError("Package storage download failed") from None

    def listing(self, package, *, missing_ok=False):
        url = _path(package)
        try:
            item = json.loads(self._get(url))
        except HTTPError as error:
            if missing_ok and error.code == 404:
                return []
            raise
        count = item.get("version_count")
        if (item.get("package_type") != "nuget" or item.get("visibility") != "private"
                or item.get("name", "").casefold() != package.casefold()
                or (item.get("owner") or {}).get("login", "").casefold() != "immutive"
                or (item.get("repository") or {}).get("full_name", "").casefold() != self.repo.casefold()
                or type(count) is not int or count < 0):
            raise ValueError("Package scope or version count mismatch")
        result, ids, names = [], set(), set()
        for page in range(1, (count + 99) // 100 + 1):
            rows = json.loads(self._get(f"{url}/versions?per_page=100&page={page}"))
            if not isinstance(rows, list) or len(rows) != min(100, count - len(result)):
                raise ValueError("Registry changed during pagination")
            for row in rows:
                number, name, created = (row.get(k) for k in ("id", "name", "created_at"))
                if (type(number) is not int or number < 1 or number in ids or not isinstance(name, str)
                        or not name or name.casefold() in names or not isinstance(created, str) or not created):
                    raise ValueError("Invalid or duplicate registry version")
                result.append(dict(id=number, name=name, created_at=created))
                ids.add(number)
                names.add(name.casefold())
        return result

    def fetch(self, package, version):
        _path(package)
        if not re.fullmatch(r"[0-9]+(?:\.[0-9]+){2}(?:-[A-Za-z0-9.-]+)?", version, re.ASCII):
            raise ValueError("Invalid package version")
        services = json.loads(self._get(FEED))["resources"]
        bases = [r["@id"] for r in services if r.get("@type") == "PackageBaseAddress/3.0.0"]
        if len(bases) != 1 or not re.fullmatch(
                r"https://nuget\.pkg\.github\.com/Immutive/(?:[a-z0-9_-]+/)*[a-z0-9_-]+/?", bases[0], re.I | re.ASCII):
            raise ValueError("Unexpected PackageBaseAddress")
        name, value = package.lower(), version.lower()
        return self._get(f"{bases[0].rstrip('/')}/{name}/{value}/{name}.{value}.nupkg", blob=True)

    def push(self, path):
        package = Path(path).resolve(strict=True)
        if not package.is_file() or package.suffix != ".nupkg":
            raise ValueError("Expected a NuGet package")
        with TemporaryDirectory() as tmp:
            config = Path(tmp) / "NuGet.Config"
            config.write_text('<configuration><packageSources><clear/>'
                              f'<add key="Immutive" value="{FEED}"/></packageSources></configuration>', encoding="utf-8")
            env = dict(DOTNET_CLI_HOME=tmp, HOME=tmp, DOTNET_NOLOGO="1",
                       DOTNET_CLI_TELEMETRY_OPTOUT="1",
                       NuGetPackageSourceCredentials_Immutive=f"Username={self.actor};Password={self._token};ValidAuthenticationTypes=Basic")
            result = self._http.execute(["dotnet", "nuget", "push", str(package), "--source", "Immutive",
                                     "--no-symbols", "--configfile", str(config)], cwd=tmp, env=env,
                                    timeout=300)
            if result.returncode != 0:
                raise RuntimeError("GitHub Packages push failed. Check the registry before retrying.")

    def delete(self, package, version_id):
        if type(version_id) is not int or version_id < 1:
            raise ValueError("Invalid package version ID")
        self._get(f"{_path(package)}/versions/{version_id}", method="DELETE")
