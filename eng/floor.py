"""Use only the minimum Invariants package reviewed for StructuralView.Validation."""
from hashlib import sha256
from pathlib import Path
import json
import os
from urllib.request import HTTPRedirectHandler, build_opener
import re
import shutil
from xml.etree import ElementTree as ET
from zipfile import ZipFile

PACKAGE = "Immutive.Invariants"


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ValueError("Unexpected dependency redirect")


def version(value):
    if not isinstance(value, str) or not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", value):
        raise ValueError("Invalid Invariants version")
    return tuple(map(int, value.split(".")))


def fetch(minimum, checksum):
    version(minimum)
    if not checksum or not re.fullmatch("[a-f0-9]{64}", checksum) or not checksum.strip("0"):
        raise ValueError("A reviewed SHA-256 is required before downloading a dependency")
    name = PACKAGE.lower()
    url = f"https://api.nuget.org/v3-flatcontainer/{name}/{minimum}/{name}.{minimum}.nupkg"
    with build_opener(NoRedirect()).open(url, timeout=30) as response:
        if response.status != 200 or response.geturl() != url:
            raise ValueError("Unexpected dependency source")
        data = response.read(16 * 1024 * 1024 + 1)
    if len(data) > 16 * 1024 * 1024 or sha256(data).hexdigest() != checksum:
        raise ValueError("Downloaded minimum package hash mismatch")
    return data


def minimum_package(root, minimum, current, external=None, digest=None):
    version(minimum)
    name = f"{PACKAGE}.{minimum}.nupkg"
    if current.name != name and external is None:
        digest = digest or os.getenv("IMMUTIVE_INVARIANTS_MINIMUM_SHA256")
        data = fetch(minimum, digest)
        folder = root / "reviewed"
        folder.mkdir(parents=True)
        external = folder / name
        external.write_bytes(data)
    return external, digest


def prepare(root, minimum, current, external=None, digest=None):
    version(minimum)
    expected = f"{PACKAGE}.{minimum}.nupkg"
    if external is not None or digest is not None:
        if not external or not digest or current.name == expected:
            raise ValueError("Use an explicit hash and a separate floor only for mixed versions")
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
