"""Use only the minimum Invariants package reviewed for StructuralView.Validation."""
from hashlib import sha256
from pathlib import Path
import json
import os
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, build_opener
import re
import shutil
from xml.etree import ElementTree as ET
from zipfile import ZipFile

if __package__:
    from . import route
else:
    import route

PACKAGE = "Immutive.Invariants"
# Released dependency of StructuralView.Validation, independent of the next Invariants build.
RELEASE_PINS = {
    "1.0.0-alpha.1": "acdb85cabb7ab5691d880ce1efaca2702554fb8defa2bac1a3e449557187b745",
    "1.0.0": "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b",
}


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ValueError("Unexpected dependency redirect")


def order(value):
    if not isinstance(value, str) or not route.tag_version(route.INV, value):
        raise ValueError("Invalid Invariants version")
    return route.version_order(value)


class ReleaseRedirect(HTTPRedirectHandler):
    @staticmethod
    def allowed(url):
        parsed = urlsplit(url)
        return parsed.scheme == "https" and parsed.netloc in (
            "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com")

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if not self.allowed(newurl):
            raise ValueError("Unexpected Release dependency redirect")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def fetch(minimum, checksum):
    order(minimum)
    if not checksum or not re.fullmatch("[a-f0-9]{64}", checksum) or not checksum.strip("0"):
        raise ValueError("A reviewed SHA-256 is required before downloading a dependency")
    name = PACKAGE.lower()
    url = f"https://api.nuget.org/v3-flatcontainer/{name}/{minimum}/{name}.{minimum}.nupkg"
    def download_release():
        # Read the exact public Release asset, not a package registry upload.
        release = f"https://github.com/Immutive/Immutive/releases/download/invariants/v{minimum}/{PACKAGE}.{minimum}.nupkg"
        with build_opener(ReleaseRedirect()).open(release, timeout=30) as response:
            if response.status != 200 or not ReleaseRedirect.allowed(response.geturl()):
                raise ValueError("Unexpected Release dependency source")
            return response.read(16 * 1024 * 1024 + 1)

    if minimum in RELEASE_PINS or "-" in minimum:
        data = download_release()
    else:
        try:
            with build_opener(NoRedirect()).open(url, timeout=30) as response:
                if response.status != 200 or response.geturl() != url:
                    raise ValueError("Unexpected dependency source")
                data = response.read(16 * 1024 * 1024 + 1)
        except HTTPError as error:
            if error.code != 404:
                raise
            data = download_release()
    if len(data) > 16 * 1024 * 1024 or sha256(data).hexdigest() != checksum:
        raise ValueError("Downloaded minimum package hash mismatch")
    return data


def minimum_package(root, minimum, current, external=None, digest=None):
    order(minimum)
    name = f"{PACKAGE}.{minimum}.nupkg"
    reviewed = RELEASE_PINS.get(minimum)
    # Once released, a local build with the same version is a different input.
    if not reviewed and current.name == name:
        return external, digest
    if digest is None and external is None:
        digest = os.getenv("IMMUTIVE_INVARIANTS_MINIMUM_SHA256") or reviewed
    if reviewed and digest != reviewed:
        raise ValueError("Configured and reviewed dependency hashes conflict")
    if external is None:
        data = fetch(minimum, digest)
        folder = root / "reviewed"
        folder.mkdir(parents=True)
        external = folder / name
        external.write_bytes(data)
    return external, digest


def prepare(root, minimum, current, external=None, digest=None):
    order(minimum)
    expected = f"{PACKAGE}.{minimum}.nupkg"
    reviewed = RELEASE_PINS.get(minimum)
    if reviewed and digest != reviewed:
        raise ValueError("Expected the reviewed dependency hash")
    if external is not None or digest is not None:
        if not external or not digest or (not reviewed and current.name == expected):
            raise ValueError("Use a pinned external package for a released or mixed version")
        source = external
    else:
        source = current
    if source.name != expected or source.is_symlink() or not source.is_file():
        raise ValueError("Supply the verified minimum package and its reviewed SHA-256")
    feed = root / "feed"
    feed.mkdir(parents=True)
    staged = Path(shutil.copyfile(source, feed / expected))
    actual = sha256(staged.read_bytes()).hexdigest()
    if digest is not None and actual != digest:
        raise ValueError("Minimum package hash mismatch")
    with ZipFile(staged) as archive:
        spec = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        if spec.findtext(".//{*}id") != PACKAGE or spec.findtext(".//{*}version") != minimum:
            raise ValueError("Wrong minimum package identity")
    config = root / "NuGet.Config"
    config.write_text("""<configuration>
<packageSources><clear/><add key="floor" value="feed"/><add key="public" value="https://api.nuget.org/v3/index.json"/></packageSources>
<packageSourceMapping>
  <packageSource key="floor"><package pattern="Immutive.*"/></packageSource>
  <packageSource key="public"><package pattern="*"/></packageSource>
</packageSourceMapping></configuration>""", encoding="utf-8")
    cache = root / "packages"
    if cache.exists():
        raise ValueError("Use an empty restore cache")
    options = [f"-p:VerifiedInvariantsVersion={minimum}", f"-p:RestoreConfigFile={config}",
               f"-p:RestorePackagesPath={cache}"]
    return options, actual


def verify(root, minimum, digest):
    name = PACKAGE.lower()
    path = root / "packages" / name / minimum / f"{name}.{minimum}.nupkg"
    if not path.is_file() or sha256(path.read_bytes()).hexdigest() != digest:
        raise ValueError("Restored Invariants bytes did not match the reviewed dependency")
    print("PASS Invariants minimum", minimum, digest, flush=True)


def read_minimum(sv):
    return json.loads((sv / "eng/products.json").read_bytes())["products"]["structuralview"]["invariantsMinimum"]
