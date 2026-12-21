"""Add search hints to existing, version-specific entries. Never create destinations."""
import re

from package_guides import LABEL, UI, EDITING


# These words describe the task at a section. Related words can narrow an
# intent but carry less weight on their own. No global query substitutions.
UNDO = "undo 取消 取消し 取り消し 取り消す 取り消したい 元に戻す 一手戻す アンドゥ"
REDO = "redo やり直し やり直す やり直したい リドゥ"
DISCARD = "discard cancel revert reset 破棄 全取消 取消 取り消し キャンセル"
SAVE = "save saving 保存 保存する 保存できない"
COMMIT = "commit confirm 確定 確定する コミット"
CHECK = "validation validate validating 検証 検査 バリデーション"
DIFF = "diff difference differences compare comparison 比較 比べる 差分"
SORT = "sort sorting reorder 並べ替え 並び替え 並べ替える ソート"
FILTER = "filter filtering 絞り込み 絞込み 絞り込む 抽出 フィルタ フィルター"
LANGUAGE = ("localization localisation localize localise translation translate language languages "
            "i18n l10n multilingual 多言語 多言語化 翻訳 ローカライズ 言語切替 言語切り替え")
READ_ONLY = "readonly read-only 読取専用 読み取り専用 読取り専用 読みとり専用"
GRID = "grid grids list 一覧 グリッド"
TABLE = "table tables 表 一覧表"
KEY = "key keys キー"
ROWS = f"{SORT} {FILTER} {GRID} rows 行"
CHANGES = "changes changed 変更点 変更箇所"

# Section or qualified symbol → (primary terms, related terms).
# Keep API names scoped. Revert discards a draft, Undo walks its history.
TOPICS = {
    "editing/#history": (f"{UNDO} {REDO} {DISCARD} history 履歴", "draft last edit changes 下書き 変更"),
    "EditSession.Undo": ("", UNDO),
    "EditSession.Redo": ("", REDO),
    "EditSession.Revert": ("", DISCARD),
    "editing/#commit": (f"{SAVE} {COMMIT}", "warning warnings with changes 警告 警告確認 保存条件"),
    "EditSession.CommitAsync": ("", f"{SAVE} {COMMIT}"),
    "EditSession.CommitConfirmedAsync": ("", "confirm warnings 警告 確認"),
    "migration/#storage": ("persistence persist 永続化", SAVE),
    "editing/#input": ("invalid conversion 変換エラー 入力不正 不正入力", "text input error 入力 minus sign マイナス マイナス記号"),
    "validation/": (f"{CHECK} 単独検証", "standalone without editing input モデル 単体 入力"),
    "validation/#issues": ("warning warnings errors 警告 エラー", CHECK),
    "validation/#messages": ("messages メッセージ", f"{CHECK} {LANGUAGE}"),
    "comparison/": (DIFF, "two snapshots objects find 前後 オブジェクト"),
    "comparison/#changes": (CHANGES, "what kinds 種類"),
    "comparison/#matching": ("where 条件", f"{DIFF} {FILTER} {CHANGES}"),
    "examples/#compare": ("", f"{DIFF} service settings サービス 設定"),
    "editing/#grid": (ROWS, f"{TABLE} editable group grouping 編集 グループ化"),
    "EditSession.RowView": ("", ROWS),
    "blazor/#grid": ("", ROWS),
    "wpf/#views": ("", ROWS),
    "winforms/#views": ("", ROWS),
    "display/#language": (LANGUAGE, "switch change labels report 表示名 レポート"),
    "editing/#permissions": (f"{READ_ONLY} permissions disable 編集禁止 コピー禁止 権限", "read only editing copy"),
    "EditMode.ReadOnly": ("", READ_ONLY),
    "display/#tables": (TABLE, f"{GRID} export render tree 出力 ツリー"),
    "ui/#screens": ("", f"{GRID} {TABLE} editable 編集"),
    "selection/#restore": ("restore 復元", f"{SAVE} selection 選択"),
    "selection/#identity": ("identifier identifiers identity 識別子 識別", KEY),
    "selection/#keys": (KEY, f"{SORT} match track by position index 位置 順番"),
    "concepts/#sources": ("reflection manual 属性なし 属性を付けられない 手動定義", "without attributes schema"),
    "adoption/#measure": ("adoption rollback 段階導入 段階的な導入 切り戻し", "gradual phased roll back pilot"),
    "invariants/": ("invariants invariant factory TryCreate 不変条件 ファクトリ 生成前", "construction 構築 コンストラクター"),
    "overview/#projects": ("projects assemblies プロジェクト 複数プロジェクト 別プロジェクト", "multiple separate references"),
}


def prepare(index, lang, packages):
    """Keep package labels and readable previews independent of code length."""
    labels = {LABEL[p].lower(): LABEL[p] for p in packages}
    shared = " / ".join(labels.values())
    screens = " / ".join(LABEL[p] for p in packages if p in UI)

    def localized(words):
        return words if lang == "ja" else " ".join(w for w in words.split() if w.isascii())

    for row in index:
        path = row["url"].removeprefix("ja/")
        slug, _, anchor = path.partition("/")
        key = path
        if slug == "api" and anchor.startswith("generator/"):
            name = path.partition("#")[2]
            if name in ("BeginEdit", "Values.ByIndex", "Values.Move", "Editor"):
                package = "Editing"
            elif name in ("Create", "TryCreate") or name.startswith("INV"):
                package = "Invariants"
            elif name in ("SVGEN005", "SVGEN006"):
                package = "Validation"
            else:
                package = "Core"
        elif slug == "api" and anchor and not anchor.startswith("#") and anchor != "coverage/":
            # The full type is already in the title. Store just the package once.
            package = row["page"].split(" · ")[0]
            key = re.sub(r"<[^>]*>", "", row["title"].partition("(")[0])
        elif slug == "api" and anchor.startswith("#"):
            package = row["title"].split(" · ")[0]
        elif slug == "ui":
            package = screens
        elif slug in ("overview", "adoption", "api"):
            package = shared
        elif slug in ("examples", "playground") and EDITING in packages:
            package = "Core / Editing"
        else:
            package = labels.get(slug, "Core")
        row["page"] = package
        if key in TOPICS:
            primary, related = TOPICS[key]
            if primary:
                row["terms"] = localized(primary)
            if related:
                row["related"] = localized(related)
    return index
