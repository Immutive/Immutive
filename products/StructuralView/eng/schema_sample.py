"""Compose the downloadable sample and the SDK test from the same fenced blocks."""
from dataclasses import dataclass
from textwrap import indent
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
    prefix, _, rest = program.partition("\n\nvar diff = ")
    loop, _, model = ("var diff = " + rest).partition("\n\n")
    if (not loop.startswith("var diff = App.StructureSchema.Compare(")
            or indent(loop.replace("App.StructureSchema.Compare(", "schema.Compare("), "    ") not in report
            or report.count(".Compare(") != 1 or ".Select(" in report):
        raise ValueError("Report must use the quick start comparison and translation loop.")
    code = "\n\n".join([prefix, pick.rstrip(), narrow.rstrip(), "Report(schema, before, after);",
                       report.rstrip(), define.rstrip(), model])
    return SchemaSample(code, choices, narrow, shortcut, focused)
