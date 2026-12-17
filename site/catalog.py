"""Build the Playground picker from the same sources the C# compiler sees."""
from pathlib import Path
import re

from content import REPOSITORY, _highlight


def entries(root, revision, ja):
    source = root / "docs" / ("use-cases.ja.md" if ja else "use-cases.md")
    cases = root / "site/Scenarios"
    registry = (cases / "Samples.cs").read_text(encoding="utf-8")
    ids = re.findall(r"\bCase(\d+)\.Example\.Run\b", registry)
    expected = [f"{number:02}" for number in range(1, len(ids) + 1)]
    rows = [line.split("|") for line in source.read_text(encoding="utf-8").splitlines()
            if re.match(r"^\|\s*\d+\s*\|", line)]
    files = sorted(file.stem[4:] for file in cases.glob("Case*.cs"))
    if (not ids or any(len(row) != 6 or not row[2].strip() or not row[3].strip() for row in rows)
            or [row[1].strip() for row in rows] != expected or ids != expected or files != expected):
        raise ValueError(f"Match the use cases in {source.name}, CaseNN.cs and Samples.cs in numeric order.")

    result = []
    for number, row in zip(ids, rows):
        path = cases / f"Case{number}.cs"
        prompts = path.read_text(encoding="utf-8").splitlines(keepends=True)
        if len(prompts) < 3:
            raise ValueError(f"Missing example or prompt in {path}")
        input_label, hint = [], []
        for line, tag, pair in zip(prompts[:2], ("Input", "Try"), (input_label, hint)):
            match = re.fullmatch(rf"// {tag}: (.+?) \| (.+)", line.strip())
            if not match or not all(t.strip() for t in match.groups()):
                raise ValueError(f"Expected English and Japanese {tag} in {path}")
            pair.extend(match.groups())
        example = "".join(prompts[2:]).lstrip()
        if f"namespace Scenarios.Case{number};" not in example:
            raise ValueError(f"Wrong implementation for Case{number}")
        test = re.search(r"\]\(\.\./([^)]*)\)", row[4])
        if not test or not (root / test.group(1).split("#")[0]).is_file():
            raise ValueError(f"Missing verification source for Case{number}")
        blob = f"{REPOSITORY}/blob/{revision}/"
        result.append(dict(Title=row[2].strip().replace("`", ""), Input=input_label[int(ja)], Hint=hint[int(ja)],
                           Code=_highlight(example, "csharp", ""),
                           Search=" ".join(sorted(set(re.findall(r"\b[A-Za-z_][\w]*", example)))),
                           Source=blob + path.relative_to(root).as_posix(),
                           Test=blob + test.group(1)))
    return result


def link_examples(article, route, local, ja, count):
    """Keep the original tests and add direct links to the compiled examples next to them."""
    if route == "docs/use-cases/":
        found = []

        def button(match):
            number = match[1]
            found.append(number)
            title = f"例 {number} を試す" if ja else f"Try example {number}"
            return (f'<td><a class="try-it" aria-label="{title}" href="{local}playground/?case={number}">'
                    f'<span aria-hidden="true">▷</span> {number}</a></td>')

        article["html"] = re.sub(r'<td>(\d{2,})</td>', button, article["html"])
        if found != [f"{n:02}" for n in range(1, count + 1)]:
            raise ValueError("The case table does not link to every example.")
    if route == "docs/public-types/":
        def links(match):
            def button(number):
                if not 1 <= int(number[0]) <= count:
                    raise ValueError(f"Unknown example {number[0]} in public types.")
                return f'<a href="{local}playground/?case={number[0]}">{number[0]}</a>'
            return re.sub(r"\d{2,}", button, match[0])

        article["html"] = re.sub(r"<td>\d{2,}(?:[,・ ]+\d{2,})*</td>", links, article["html"])
