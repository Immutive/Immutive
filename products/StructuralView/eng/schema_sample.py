"""Compose the downloadable sample and the SDK test from the same fenced blocks."""
from dataclasses import dataclass
from textwrap import dedent, indent
import re


def blocks(text, language):
    return re.findall(rf"^```{language}\n(.*?)^```$", text, re.MULTILINE | re.DOTALL)


@dataclass(frozen=True)
class SchemaSample:
    program: str
    choices: dict[str, str]
    selected: str
    shortcut: str
    focused_output: str


def compose(program, guide):
    pick, report, narrow, shortcut, define = blocks(guide, "csharp")
    focused, = blocks(guide, "text")
    choices = dict(re.findall(r'^    "(\w+)" => (.*),$', pick, re.MULTILINE))
    if choices != {"attributes": "App.StructureSchema", "reflection": 'StructureSchema.From<App>("app")',
                   "code": "DefineApp()"} or blocks(guide, "sh") != [
            "".join(f"dotnet run -- {name}\n" for name in choices)]:
        raise ValueError("Keep three runnable schema sources in the documented order.")

    # Only the schema and optional selection vary. Keep the quick start's exact report loop.
    # 変えるのは定義と任意の選択。比較から出力までは入門と同じコードを使う。
    # Earlier releases use top-level statements. Keep the model and entry point in place.
    match = re.search(r"^(?P<pad> *)var diff = .*?^(?P=pad)}$", program, re.M | re.S)
    if not match:
        raise ValueError("Missing quick start comparison loop.")
    loop = dedent(match[0])
    if (not loop.startswith("var diff = App.StructureSchema.Compare(")
            or indent(loop.replace("App.StructureSchema.Compare(", "schema.Compare("), "    ") not in report
            or report.count(".Compare(") != 1 or ".Select(" in report):
        raise ValueError("Report must use the quick start comparison and translation loop.")
    replacement = "\n\n".join([pick.rstrip(), narrow.rstrip(), "Report(schema, before, after);",
                                report.rstrip(), define.rstrip()])
    code = program.replace(match[0], indent(replacement, match["pad"]), 1)
    return SchemaSample(code, choices, indent(narrow, match["pad"]), shortcut, focused)
