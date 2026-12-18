"""Build the homepage from the console programs exercised by eng/verify_usage.py."""
from html import escape
from markdown_it import MarkdownIt

from content import _heading_id, _highlight
from icons import icon


def examples(markdown):
    """Use the guide's field declarations, code, fragment IDs and expected console output."""
    sections = []
    seen = set()
    tokens = MarkdownIt().parse(markdown)
    for i, token in enumerate(tokens):
        if token.type == "heading_open":
            slug = _heading_id(tokens[i + 1].content, seen)
            if token.tag == "h2":
                sections.append((slug, []))
        if token.type == "fence" and token.info in ("csharp", "text"):
            if not sections:
                raise ValueError("Keep each program and result under its own heading.")
            sections[-1][1].append((token.info, token.content))
    if len(sections) != 3:
        raise ValueError("Expected three ways to define the quote schema.")
    programs = []
    for (slug, blocks), api in zip(sections, ("Quote.StructureFields", "StructureSchema.Define", ".Extend(")):
        if [kind for kind, _ in blocks] != ["csharp", "text"]:
            raise ValueError(f"Missing program or result for {slug}.")
        code, output = (body for _, body in blocks)
        using, _, rest = code.partition("\n\n")
        usage, _, model = rest.rstrip().rpartition("\n\n")
        if (using != "using Immutive.StructuralView;" or api not in usage or "schema.Read(quote)" not in usage
                or "new Quote(50, 2)" not in usage or not output.strip()
                or not model.endswith("public sealed record Quote(int UnitPrice, int Quantity);")
                or ('[GenerateStructureSchema("quote")]' in model) != (api != "StructureSchema.Define")):
            raise ValueError(f"Check the declaration, schema and value in {slug}.")
        programs.append((slug, model, usage, output.strip(), code))
    return programs


def snippet(code):
    # Allow a narrow display to wrap after '(' without splitting method names or editing the source.
    return _highlight(code, "csharp", "").replace("(</span>", "(</span><wbr>")


def first_schema(markdown, local, t):
    choices = [
        ("attribute", t("Attribute", "属性で宣言"),
         t("Generate typed fields and read just the unit price.", "属性から項目を生成し、単価だけを読みます。")),
        ("runtime", t("Runtime", "動的に定義"),
         t("Pass --price-only to leave out quantity.", "--price-only を付けて実行すると、数量を省きます。")),
        ("extend", t("Extend", "拡張"),
         t("Add a subtotal without changing the record.", "元の型を変えずに、小計を追加します。")),
    ]
    controls, panels = [], []
    for (key, label, hint), (slug, model, usage, output, code) in zip(choices, examples(markdown)):
        selected = " checked" if not controls else ""
        controls.append(f"""<input class="sr-only" type="radio" name="schema" id="choose-{key}"
 aria-controls="code-{key}"{selected}><label for="choose-{key}">{label}</label>""")
        # Present the model first. Copy the original, valid top-level C# program with its record last.
        # 画面は宣言から見せ、コピー時は原稿どおりトップレベルの処理を型宣言の前に置く。
        panels.append(f"""<div class="schema-panel" id="code-{key}" data-program="{escape(code)}">
<div class="schema-hint">{hint}</div>
<div class="schema-code">
<div class="code-label">{t("Model", "モデル")}</div>
<pre class="quote-model"><code>{snippet(model)}</code></pre>
<div class="code-label">{t("Read the quote", "見積もりを読む")}</div>
<pre class="quote-usage"><code>{snippet(usage)}</code></pre>
</div>
<div class="schema-output"><span>{t("Output", "実行結果")}</span><samp>{escape(output)}</samp></div>
<div class="schema-links">
<a class="full-code" href="{local}docs/first-schema/#{slug}">{t("Full code", "コード全文")}</a>
<a class="setup" href="{local}docs/first-schema/">{t("Setup", "実行手順")}{icon("arrow")}</a>
<button type="button" class="copy-program" hidden>{icon("copy")}<span>{t("Copy Program.cs", "Program.cs をコピー")}</span></button></div>
</div>""")
    return f"""<fieldset class="starter">
<legend class="sr-only">{t("Define a quote schema in C#", "C# で見積もりのスキーマを定義する")}</legend>
<div class="schema-modes">{"".join(controls)}<span aria-hidden="true">C#</span></div>
<div class="schema-panels" aria-live="polite">{"".join(panels)}</div></fieldset>"""
