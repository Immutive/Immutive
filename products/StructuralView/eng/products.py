"""Read the product definition from the reviewed tree. Never infer scope from uploaded assets."""
from dataclasses import dataclass
import json
import re
import subprocess
from xml.etree import ElementTree as ET

from package_set import DEPENDENCIES, INVARIANTS

MARKER = "eng/products.json"
SV, INV = "structuralview", "invariants"
GROUPS = {SV: tuple(x for x in DEPENDENCIES if x != INVARIANTS), INV: (INVARIANTS,)}
STABLE = r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
CANDIDATE = STABLE + r"(?:-(?:alpha|beta|rc)\.[1-9][0-9]*)?"


def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Repeated manifest key: " + key)
        result[key] = value
    return result


@dataclass(frozen=True)
class Product:
    name: str
    version: str
    packages: tuple
    minimum: str | None

    @property
    def tag(self):
        return self.name + "/v" + self.version


def parse(raw, props, name):
    manifest = json.loads(raw, object_pairs_hook=unique)
    if (not isinstance(manifest, dict) or set(manifest) != {"schema", "products"}
            or type(manifest["schema"]) is not int or manifest["schema"] != 1
            or not isinstance(manifest["products"], dict) or manifest["products"].keys() != GROUPS.keys()
            or name not in GROUPS):
        raise ValueError("Unexpected product manifest")
    products = manifest["products"]
    sv = products[SV]
    minimum = sv.get("invariantsMinimum") if isinstance(sv, dict) else None
    if not isinstance(minimum, str) or not re.fullmatch(CANDIDATE, minimum):
        raise ValueError("Invalid Invariants dependency floor")
    for key, ids in GROUPS.items():
        expected = dict(tagPrefix=key + "/v", packages=list(ids))
        if key == SV:
            expected["invariantsMinimum"] = minimum
        if products[key] != expected:
            raise ValueError("Unexpected product or order: " + key)
    build = ET.fromstring(props)
    field = "InvariantsVersion" if name == INV else "Version"
    values = build.findall("PropertyGroup/" + field)
    if len(values) != 1 or not re.fullmatch(CANDIDATE, values[0].text or ""):
        raise ValueError("Expected one product version in " + field)
    if (name == SV and "-" not in values[0].text and not values[0].text.startswith("0.")
            and (minimum.startswith("0.") or "-" in minimum)):
        raise ValueError("Stable StructuralView requires a stable Invariants floor")
    return Product(name, values[0].text, GROUPS[name], minimum if name == SV else None)


def read(root, name, *, commit=None, tag=None):
    def data(path):
        if commit is None:
            return (root / path).read_bytes()
        return subprocess.check_output(["git", "show", f"{commit}:{path}"], cwd=root)
    product = parse(data(MARKER), data("Directory.Build.props"), name)
    if tag is not None and (product.version.startswith("0.") or "-" in product.version):
        raise ValueError("Legacy distribution requires a stable v1+ tag; use the monorepo release route for prereleases")
    if tag is not None and product.tag != tag:
        raise ValueError("Product tag must match the selected product and its version")
    return product


def plan(root):
    for key in GROUPS:
        product = read(root, key)
        print(product.tag, "(development only)" if product.version.startswith("0.") else "", *product.packages)
        if product.minimum:
            print("  Immutive.Invariants >=", product.minimum)
