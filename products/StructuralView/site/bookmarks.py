"""Check old guide URLs against the working tree, including anchors with no internal links."""
import argparse
from pathlib import Path, PurePosixPath
import subprocess

from check_links import Page
from content import PAGES, render, sources
from navigation import guide_routes


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, encoding="utf-8", stderr=subprocess.PIPE)


def bookmarks(root, base):
    # Resolve once. Read Markdown blobs directly, never check out or run the base revision.
    # 比較元を一度だけ確定し、以前のコードを実行せずに Markdown だけを読む。
    try:
        commit = git(root, "rev-parse", "--verify", "--end-of-options", base + "^{commit}").strip()
    except subprocess.CalledProcessError as error:
        raise ValueError(f"Unknown base {base!r}. Fetch the commit and specify --base again.") from error
    files = set(git(root, "ls-tree", "--full-tree", "-r", "-z", "--name-only", commit).split("\0"))
    docs = (PurePosixPath(name) for name in files if name.startswith("docs/") and name.count("/") == 1
            and name.endswith(".md"))
    previous = guide_routes(docs, files.__contains__)
    if not previous:
        raise ValueError(f"No guide pages in base {commit}. Check --base.")
    current = sources(root)
    by_route = {route: name for name, route in current.items()}

    def ids(source, routes, markdown):
        article = render(root, source, routes, commit, markdown=markdown)
        page = Page(article["html"])
        if page.duplicates:
            raise ValueError(f"Duplicate anchors in {source}. Rename {sorted(page.duplicates)}.")
        return page.ids

    errors = []
    count = 0
    for old, route in sorted(previous.items(), key=lambda item: item[1]):
        text = git(root, "cat-file", "blob", f"{commit}:{old}")
        anchors = ids(old, previous, text)
        count += len(anchors)
        url = PAGES + route
        if route not in by_route:
            errors.append(f"{url} — restore the guide {old}")
            continue
        source = by_route[route]
        candidate = (root / source).read_text(encoding="utf-8")
        if candidate != text:
            for key in sorted(anchors - ids(source, current, candidate)):
                errors.append(f'{url}#{key} — restore the heading or add <a id="{key}"></a> in {source}')

    if not count:
        raise ValueError(f"No guide anchors in base {commit}. Check --base.")
    if errors:
        raise ValueError(f"Lost bookmarks from {commit}\n" + "\n".join(errors))
    return f"Kept {len(previous)} guide URLs and {count} anchors from {commit}."


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, help="Local Git revision containing the published guides")
    args = parser.parse_args()
    try:
        print(bookmarks(Path(__file__).resolve().parents[1], args.base))
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"{error}\n")
