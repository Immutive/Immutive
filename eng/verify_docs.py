"""Markdown のリポジトリ内リンク、見出し、README からガイドへの経路を検査する。"""
import re
import subprocess
from urllib.parse import unquote


def anchors(text):
    # このリポジトリで使う ATX 見出しと重複する見出しを扱う。
    names = set()
    for heading in re.findall(r"^#{1,6} (.+)$", text, re.M):
        title = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", heading.strip())
        slug = re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")
        name = slug
        number = 0
        while name in names:
            number += 1
            name = f"{slug}-{number}"
        names.add(name)
    return names | set(re.findall(r'<a (?:id|name)="([^"]+)"', text))


def check_navigation(root, documents):
    pages = {p: re.sub(r"^```.*?^```[ \t]*$", "", p.read_text(encoding="utf-8"), flags=re.M | re.S)
             for p in documents}
    sections = {p: anchors(text) for p, text in pages.items()}
    links = {p: set() for p in pages}
    errors = []
    for page, text in pages.items():
        for url in re.findall(r"\]\(([^)\s]+)\)", text):
            file, _, anchor = url.partition("#")
            if ":" in file or file.startswith("/"):
                continue
            target = (page.parent / unquote(file)).resolve() if file else page
            if target in pages:
                links[page].add(target)
            if (not target.is_relative_to(root) or not target.exists() or
                    (target in sections and anchor and unquote(anchor) not in sections[target])):
                errors.append(f"{page.relative_to(root)} → {url}")
    pending = [root / "README.md"]
    seen = set()
    while pending:
        page = pending.pop()
        if page not in seen:
            seen.add(page)
            pending.extend(links[page])
    for page in sorted(pages.keys() - seen):
        if page.is_relative_to(root / "docs"):
            errors.append(f"README.md から到達できません。{page.relative_to(root)}")
    if errors:
        raise RuntimeError("\n".join(errors))


def verify_docs(root):
    files = subprocess.check_output(["git", "ls-files", "-z", "--cached", "--others",
                                     "--exclude-standard", "*.md"], cwd=root).decode().split("\0")
    documents = [root / path for path in files if path and (root / path).is_file()]
    check_navigation(root, documents)
    print(f"Markdown {len(documents)} 件の内部リンクとガイドへの経路を確認しました。", flush=True)
