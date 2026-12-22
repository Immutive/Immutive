"""Rebuild the nine packages in isolation. No credentials, external feed push or tag creation."""
from pathlib import Path
import argparse
import json
from tempfile import TemporaryDirectory
import shutil

import packages
import route


def stage(feed):
    if feed.exists() or feed.is_symlink():
        raise ValueError("Start with a new package directory")
    feed.mkdir(parents=True)
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        local = root / "feed"
        local.mkdir()
        versions = packages.pack(local)
        head = packages.head()
        products = route.manifest()
        for key, product in products.items():
            isolated = root / key
            isolated.mkdir()
            ids = product["packages"]
            version, = {versions[name] for name in ids}
            for name in ids:
                shutil.copyfile(local / f"{name}.{version}.nupkg", isolated / f"{name}.{version}.nupkg")
            print("PASS scope", json.dumps(route.candidate(products, key, version, isolated, head)), flush=True)
        packages.sources(root, local)
        packages.consume(root, local, versions)
        for p in local.glob("*.nupkg"):
            shutil.copyfile(p, feed / p.name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--feed", required=True, type=Path)
    stage(parser.parse_args().feed.absolute())
