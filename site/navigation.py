"""One navigation tree for both languages. IDs match the names of the source guides."""

from pathlib import Path
import re


def quick_start_version():
    guide = (Path(__file__).resolve().parents[1] / "docs/quick-start.md").read_text(encoding="utf-8")
    version, = re.findall(r"--version (\d+\.\d+\.\d+) --source", guide)
    return version


RELEASE = quick_start_version()
# The quick start stands on its own. Customization guides are optional.
# 入門は属性とリソースの例だけで完結する。用途に合わせた指定は必要なときに読む。
QUICK_START = ("quick-start", f"Quick start · v{RELEASE}", f"属性で試す · v{RELEASE}")
SECTIONS = [
    ("Start here", "初めて試す", [
        ("", "Guide index", "ガイド一覧"),
        QUICK_START,
    ]),
    ("Customize a view", "用途に合わせる", [
        ("concepts", "Explore different views", "図で見方を変える"),
        ("first-schema", "Define a schema in C#", "C# でスキーマを定義する"),
        ("package-usage", "Track elements by ID", "要素を ID で追う"),
    ]),
    ("Design & adoption", "設計と導入の判断", [
        ("adoption", "Is it a fit?", "導入を検討する"),
        ("design", "Data, schemas and views", "入力と見方を分ける"),
        ("competitors", "Compare implementations", "他の実装と比べる"),
        ("benchmarks", "Measure performance", "性能を測る"),
        ("price-sharing", "Measure value reuse", "値の再利用を測る"),
    ]),
    ("Set up & define fields", "導入とスキーマの定義", [
        ("overview", "Install the package", "パッケージを追加する"),
        ("views", "Fields and values", "項目の定義と値の違い"),
        ("separate-projects", "Use a separate assembly", "モデルとアプリを分ける"),
        ("type-rules", "Set type and field rules", "型と項目に規則を指定する"),
        ("extensions", "Extend a schema", "スキーマを拡張する"),
        ("bulk-pricing", "Share calculations", "計算項目を共有する"),
    ]),
    ("Select & compare", "選択と比較", [
        ("selection", "Select fields", "項目を選ぶ"),
        ("keys", "Match by key", "キーで照合する"),
        ("sequences", "Match by position", "位置で照合する"),
        ("filters", "Filter elements", "要素を絞り込む"),
        ("tree", "Explore the tree", "ツリーをたどる"),
        ("price-recovery", "Detect error recovery", "エラーからの回復を調べる"),
    ]),
    ("Display & export", "表示と出力", [
        ("display", "Display a comparison", "比較結果を表示する"),
        ("display-defaults", "Translate and format", "項目を翻訳して書式を変える"),
        ("collection-display", "Label elements", "要素に表示名を付ける"),
        ("rendering", "Export a report", "レポートを出力する"),
    ]),
    ("Save & upgrade", "保存と移行", [
        ("restart", "Restore a selection", "選択を復元する"),
        ("selection-parts", "Store selections in parts", "選択を分けて保存する"),
        ("stable-ids", "Keep IDs stable", "項目の ID を固定する"),
        ("compatibility", "Check compatibility", "互換性を確認する"),
        ("upgrade-0.2", "Upgrade from v0.1", "v0.1 からの移行"),
    ]),
    ("Examples & API", "実例と API", [
        ("public-types", "Public API", "公開 API"),
        ("use-cases", "Interactive examples", "利用場面と実行例"),
        ("workflows", "End-to-end examples", "実務に沿った例"),
        ("generator", "Source generator", "ソース生成器"),
        ("generated-shapes", "Nested types & flags", "入れ子の型とフラグ"),
    ]),
    ("Verification", "検証と配布", [
        ("verification", "Run the checks", "検証手順"),
        ("distribution", "Verify a package", "配布ファイルの検証"),
        ("combination-tests", "Combination tests", "組み合わせ検査"),
        ("quality", "Ordering & display checks", "順序と表示の検査"),
        ("assurance", "Quality assurance", "品質保証"),
    ]),
]


def guides(ja):
    for en, jp, pages in SECTIONS:
        for key, english, japanese in pages:
            yield "docs/" + (key + "/" if key else ""), japanese if ja else english, jp if ja else en
