"""Generate NuGet README assets from the repository's Markdown sources."""

from __future__ import annotations

import argparse
from pathlib import Path
import posixpath
import re
import subprocess
from urllib.parse import quote, unquote, urlsplit

ROOT = Path(__file__).resolve().parents[1]
REPOSITORY = "https://github.com/Immutive/ValueCollections"
RAW = "https://raw.githubusercontent.com/Immutive/ValueCollections"
READMES = ("README.md", "README.ja.md")
# Support the repository's inline-link format and code spans. Fail closed on
# other link syntax rather than silently publishing unresolved relative URLs.
TOKEN = re.compile(r'(?P<code>(?P<ticks>`+)(?!`)[^\n]*?(?<!`)(?P=ticks)(?!`))|'
                   r'(?P<link>(?P<image>!)?\[(?P<label>[^\[\]\n]*)\]\((?P<url>[^\s()<>]+)\))')
FENCE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")
COMMIT = re.compile(r"(?:[0-9a-f]{40}|[0-9a-f]{64})\Z")
IMAGE_HOSTS = {"raw.githubusercontent.com", "img.shields.io"}


def git(*args: str, root: Path = ROOT) -> str:
    return subprocess.check_output(["git", "-C", str(root), *args], text=True, encoding="utf-8")


def tracked_files(commit: str, root: Path = ROOT) -> set[str]:
    if not isinstance(commit, str) or not COMMIT.fullmatch(commit):
        raise ValueError("README generation requires an exact Git commit.")
    return set(git("ls-tree", "-r", "--name-only", "-z", commit, root=root).rstrip("\0").split("\0"))


def resolve(url: str, image: bool, name: str, commit: str, files: set[str]) -> str:
    # Existing branch-specific file links are also versioned. The repository,
    # issue tracker, release list and other external sites remain live links.
    for prefix in (f"{REPOSITORY}/blob/main/", f"{REPOSITORY}/tree/main/", f"{RAW}/main/"):
        if url.startswith(prefix):
            url = url[len(prefix):]
            break
    parsed = urlsplit(url)
    if parsed.scheme or parsed.netloc:
        if parsed.scheme != "https" or not parsed.netloc:
            raise ValueError(f"Unsupported README URL: {url}")
        if image and parsed.hostname not in IMAGE_HOSTS:
            raise ValueError(f"Unsupported README image host: {url}")
        return url
    if parsed.query or url.startswith("/") or "\\" in url:
        raise ValueError(f"Unsupported repository README link: {url}")
    path = posixpath.normpath(unquote(parsed.path)) if parsed.path else name
    directory = path == "." or any(file.startswith(path + "/") for file in files)
    if path.startswith("../") or path == ".." or (path not in files and not directory):
        raise ValueError(f"README link does not exist at {commit}: {url}")
    if image and (directory or path not in files):
        raise ValueError(f"README image is not a file: {url}")
    base = RAW if image else f"{REPOSITORY}/{'tree' if directory else 'blob'}"
    suffix = "" if path == "." else "/" + quote(path, safe="/")
    fragment = "#" + quote(unquote(parsed.fragment), safe="-._~") if parsed.fragment else ""
    return f"{base}/{commit}{suffix}{fragment}"


def render(text: str, name: str, commit: str, files: set[str]) -> str:
    if not isinstance(commit, str) or not COMMIT.fullmatch(commit):
        raise ValueError("README generation requires an exact Git commit.")
    result = []
    fence = None
    for line in text.splitlines(keepends=True):
        marker = FENCE.match(line)
        if fence:
            result.append(line)
            if marker and marker[1][0] == fence[0] and len(marker[1]) >= len(fence) and not marker[2].strip():
                fence = None
            continue
        if marker:
            fence = marker[1]
            result.append(line)
            continue
        # Brackets and raw HTML outside recognized inline links/code spans are
        # intentionally rejected (e.g. reference links and HTML href/src).
        def plain(value):
            if any(char in value for char in "[]<>`"):
                raise ValueError(f"Unsupported README Markdown in {name}: {line.rstrip()}")
            return value

        start = 0
        parts = []
        for match in TOKEN.finditer(line):
            parts.append(plain(line[start:match.start()]))
            if match["code"]:
                parts.append(match[0])
            else:
                url = resolve(match["url"], bool(match["image"]), name, commit, files)
                parts.append(f"{match['image'] or ''}[{match['label']}]({url})")
            start = match.end()
        parts.append(plain(line[start:]))
        result.append("".join(parts))
    if fence:
        raise ValueError(f"Unclosed README code fence: {name}")
    return "".join(result)


def expected_readmes(commit: str, root: Path = ROOT) -> dict[str, bytes]:
    files = tracked_files(commit, root)
    subdir = git("rev-parse", "--show-prefix", root=root).strip()
    output = {}
    for name in READMES:
        text = render((root / name).read_text(encoding="utf-8"), name, commit, files)
        if subdir == "products/ValueCollections/":
            for kind in ("blob", "tree"):
                text = text.replace(f"{REPOSITORY}/{kind}/{commit}/",
                                    f"https://github.com/Immutive/Immutive/{kind}/{commit}/{subdir}")
            text = text.replace(f"{RAW}/{commit}/",
                                f"https://raw.githubusercontent.com/Immutive/Immutive/{commit}/{subdir}")
        output[name] = text.encode("utf-8")
    return output


def verify_readmes(archive, readme: str | None, commit: str, root: Path = ROOT) -> None:
    if readme != "README.md":
        raise ValueError("NuGet readme metadata must identify README.md.")
    for name, expected in expected_readmes(commit, root).items():
        if archive.read(name) != expected:
            raise ValueError(f"Packed README does not match the commit-pinned rendering: {name}.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    output = parser.parse_args().output
    readmes = expected_readmes(git("rev-parse", "--verify", "HEAD").strip())
    output.mkdir(parents=True, exist_ok=True)
    for name, content in readmes.items():
        (output / name).write_bytes(content)


if __name__ == "__main__":
    main()
