"""Use only the minimum Invariants package reviewed for StructuralView.Validation."""
from hashlib import sha256
from pathlib import Path
import json
import re
import shutil
from xml.etree import ElementTree as ET
from zipfile import ZipFile

PACKAGE = "Immutive.Invariants"


def prepare(root, minimum, current, external=None, digest=None):
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", minimum):
        raise ValueError("Invalid minimum")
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
