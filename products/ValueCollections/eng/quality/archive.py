"""Bind a single, path-free quality archive to the exact GitHub Release candidate."""
from io import BytesIO
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from quality.probe import summarize

NAME = "quality.zip"
PAGES = {"index.html", "quality.json", "quality.md", "comparison.json", "comparison.md",
         "history.json", "reproduce.md", "source.json", "policy.json", "baseline.json"}
SAMPLES = "paired-samples.json"


def encode(site: Path, samples: list) -> bytes:
    from quality.report import require

    require({p.name for p in site.iterdir()} == PAGES, "Incomplete or unexpected report files.")
    stream = BytesIO()
    with ZipFile(stream, "w") as archive:
        for name in sorted(PAGES):
            path = site / name
            require(path.is_file() and not path.is_symlink(), "Expected regular report files.")
            archive.writestr(ZipInfo(name), path.read_bytes(), compress_type=ZIP_DEFLATED)
        archive.writestr(ZipInfo(SAMPLES), json.dumps(samples, sort_keys=True, allow_nan=False) + "\n")
    return stream.getvalue()


def verify(data: bytes, package: Path, manifest: dict, *, reproduce: bool) -> None:
    from quality.report import bundle, require, unique, validate

    with ZipFile(BytesIO(data)) as archive:
        names = archive.namelist()
        require(len(names) == len(set(names)) and set(names) == PAGES | {SAMPLES},
                "Unexpected quality archive contents.")
        require(all(0 < item.file_size <= 16 * 1024 * 1024 for item in archive.infolist())
                and archive.testzip() is None, "Invalid quality archive.")

        def read(name):
            return json.loads(archive.read(name), object_pairs_hook=unique)

        identity = (manifest["package_id"], manifest["version"], manifest["commit"])
        candidate = validate(read("source.json"), package, identity)
        require(candidate == read("quality.json") and
                candidate["package_sha256"] == manifest["package_sha256"],
                "Quality report for another package.")
        samples = read(SAMPLES)
        require(type(samples) is list and all(set(row) == {"floor", "vc", "bcl", "vcNs", "bclNs"}
                                             for row in samples), "Unexpected sample fields.")
        require(candidate["metrics"] == summarize(samples), "Measurements differ from samples.")
        result = read("comparison.json")
        require(result["run"] != "local" and result["status"] in ("ok", "review", "no-baseline"),
                "Invalid or failed comparison.")
        # Reproduce all derived files before publishing. Older releases were
        # rendered at their own commit, so promotion checks their stored digest.
        if reproduce:
            with TemporaryDirectory() as work:
                directory = Path(work)
                site = directory / "site"
                site.mkdir()
                for name in PAGES:
                    (site / name).write_bytes(archive.read(name))
                for name in ("quality.json", "quality.md"):
                    (directory / name).write_bytes(archive.read(name))
                bundle(site / "source.json", package, directory, identity,
                       Path(__file__).with_name("policy.json"), Path(__file__).with_name("history.json"),
                       result["run"], verify=True)
