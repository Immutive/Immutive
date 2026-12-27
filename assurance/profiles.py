"""Read candidate profile declarations separately from package measurements."""
from dataclasses import dataclass
import json
from pathlib import Path
import re

from eng import route

SOURCE = Path(__file__).with_name("profiles.json")
require = route.require


@dataclass(frozen=True)
class Profile:
    reference_source: str
    scope: str
    pending: str

    def __post_init__(self):
        require(all(type(value) is str and value.strip() for value in (self.scope, self.pending)),
                "Expected candidate scope and limitations")


def reference_path(path):
    # Use the same spelling in the repository URL and on disk, also on Windows.
    require(type(path) is str and all(part not in (".", "..") and re.fullmatch(r"[\w.~-]+", part)
                                      for part in path.split("/")), "Invalid candidate reference path")
    return path


def load(products, commit):
    """Bind the reviewed profiles in this checkout to the full distribution set."""
    raw = json.loads(SOURCE.read_bytes(), object_pairs_hook=route.unique)
    owners = {name: product["root"] for product in products.values() for name in product["packages"]}
    require(type(raw) is dict and raw.keys() == owners.keys(), "Quality profile coverage mismatch")
    catalog = {}
    for name, root in owners.items():
        fields = raw[name]
        require(type(fields) is list and len(fields) == 3, f"Expected three profile fields for {name}")
        tests, scope, pending = fields
        path = "products/" + reference_path(tests)
        directory = route.ROOT / path
        require(path.startswith(root + "/") and directory.is_dir() and directory.resolve() == directory,
                f"Missing or misplaced reference for {name}: {path}")
        catalog[name] = Profile(f"{route.REPOSITORY}/tree/{commit}/{path}", scope, pending)
    return catalog


def check(row, catalog):
    """A current handoff must match its package even if the manifest was rebuilt."""
    name = row.get("id")
    require(type(name) is str and name in catalog
            and all(row.get(field) == value for field, value in vars(catalog[name]).items()),
            f"Invalid candidate profile for {name}")


def recorded(row, commit):
    """Read the original pinned fields without consulting today's catalog or directories."""
    source = row["reference_source"]
    prefix = f"{route.REPOSITORY}/tree/{commit}/products/"
    require(type(source) is str and source.startswith(prefix), "Invalid candidate reference source")
    reference_path(source[len(prefix):])
    return Profile(source, row["scope"], row["pending"])
