"""One navigation tree for both languages. IDs match the names of the source guides."""

from pathlib import Path
import re


def quick_start_version():
    guide = (Path(__file__).resolve().parents[1] / "docs/quick-start.md").read_text(encoding="utf-8")
    version, = re.findall(r"--version (\d+\.\d+\.\d+) --source", guide)
    return version


RELEASE = quick_start_version()
SECTIONS = [
    ("Start here", "はじめに", [
        ("", "Guide index", "ガイド一覧"),
        ("first-schema", "Define a schema in C#", "C# でスキーマを定義する"),
        ("quick-start", f"Quick start · v{RELEASE}", f"最初の比較 · v{RELEASE}"),
        ("concepts", "Visual guide to schemas", "スキーマを図で試す"),
        ("adoption", "Is it a fit?", "導入を検討する"),
        ("overview", "Overview & installation", "概要とインストール"),
        ("package-usage", "Order tutorial", "注文の演習"),
        ("design", "Design principles", "設計の考え方"),
        ("separate-projects", "Separate projects", "モデルとアプリを分ける"),
    ]),
    ("Define a schema", "スキーマを定義する", [
        ("views", "Schema definitions", "スキーマの定義"),
        ("generator", "Source generator", "ソース生成器"),
        ("generated-shapes", "Nested types & flags", "入れ子の型とフラグ"),
        ("type-rules", "Type & field rules", "型と項目の規則"),
        ("extensions", "Extend a schema", "スキーマの拡張"),
        ("bulk-pricing", "Shared extensions", "共通の拡張"),
    ]),
    ("Select & compare", "選択と比較", [
        ("selection", "Select fields", "項目を選ぶ"),
        ("keys", "Match by key", "キーで照合する"),
        ("sequences", "Match by position", "位置で照合する"),
        ("filters", "Filter elements", "要素を絞り込む"),
        ("tree", "Explore the tree", "ツリーをたどる"),
        ("price-recovery", "Values & errors", "値とエラー"),
    ]),
    ("Display & export", "表示と出力", [
        ("display", "Display a comparison", "比較結果を表示する"),
        ("display-defaults", "Defaults & translations", "既定値と翻訳"),
        ("collection-display", "Collection labels", "コレクションの表示名"),
        ("rendering", "Report formats", "レポートの出力形式"),
    ]),
    ("Save & upgrade", "保存と移行", [
        ("restart", "Save and restore", "保存と復元"),
        ("selection-parts", "Store selections in parts", "選択の分割保存"),
        ("stable-ids", "Stable IDs", "固定 ID"),
        ("compatibility", "Compatibility", "互換性"),
        ("upgrade-0.2", "Upgrade from v0.1", "v0.1 からの移行"),
    ]),
    ("Examples & API", "実例と API", [
        ("public-types", "Public API", "公開 API"),
        ("use-cases", "Interactive examples", "利用場面と実行例"),
        ("workflows", "End-to-end examples", "実務に沿った例"),
    ]),
    ("Verification", "検証と配布", [
        ("verification", "Run the checks", "検証手順"),
        ("distribution", "Verify a package", "配布ファイルの検証"),
        ("combination-tests", "Combination tests", "組み合わせ検査"),
        ("quality", "Order & display checks", "順序と表示の検査"),
        ("assurance", "Quality assurance", "品質保証"),
    ]),
    ("Performance", "性能", [
        ("benchmarks", "Benchmarks", "ベンチマーク"),
        ("price-sharing", "Reuse measurements", "再利用の計測"),
        ("competitors", "Library comparisons", "ライブラリの比較"),
    ])
]


def guides(ja):
    for en, jp, pages in SECTIONS:
        for key, english, japanese in pages:
            yield "docs/" + (key + "/" if key else ""), japanese if ja else english, jp if ja else en
