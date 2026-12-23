# Immutive サイトの生成と検査 / Build and test the site

[配信と復旧 / Deployment and recovery](../docs/pages-route.md) ・ [共通デザイン / Design system](../design/README.md) ・ [統合 CI / Integration](../.github/workflows/integration.yml)

同じ `/Immutive/` 配下に日英トップと4製品を組み立てます。配信用と品質確認用は別のディレクトリに出力します。以下のローカル手順は公開先を変更しません。

Build the bilingual index and four product sites under `/Immutive/`. Keep deployable files separate from candidate reports. These local commands do not publish anything.

| 出力 / Output | 用途 / Purpose |
|---|---|
| `artifacts/project` | 本番構成。全製品の `next/` と公開された版を含む。The Pages build contains development and released versions of each product. |
| `artifacts/preview` | 統合プレビュー。上記に開発候補の品質報告と検索を追加。Local review of candidate reports and search. Never deploy this directory. |
| `artifacts/released` | 版別キャッシュ。生成元のコミットごとに分離。Reusable per-commit cache, kept outside both sites. |
| `artifacts/screens` | 日英の PNG。Screenshots for visual review. |

## 本番構成を再現する / Reproduce the Pages build

リポジトリ直下で、対象コミットと一致する作業ツリー、完全な Git 履歴と全タグを使います。Python 3.12、.NET SDK 10.0.405 と 11.0.101、Chromium、日本語フォント（例 Noto CJK）を用意してください。出力先はキャッシュを除き毎回新しいパスを使います。

Run from a clean checkout at the intended commit with full history and all tags. Use Python 3.12, .NET SDKs 10.0.405 and 11.0.101, Chromium and a Japanese font. Use fresh output paths except for the release cache.

```sh
set -eu
sha=$(git rev-parse HEAD)
mkdir -p artifacts
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B -m unittest discover -s portal -v
python3 -B portal/releases_index.py --main "$sha" > artifacts/releases.json
python3 -B eng/website_ci.py --preview-archive --output artifacts/snapshot
env -u GH_TOKEN -u GITHUB_TOKEN python3 -B portal/site.py build --sv-archive artifacts/snapshot \
  --cache artifacts/released --releases artifacts/releases.json --output artifacts/project
python3 -B portal/production.py verify artifacts/project --commit "$sha"
python3 -B portal/browser.py artifacts/project --screens artifacts/screens
```

[版の検出](releases_index.py) は GitHub の公開 Release を全ページ読みます。`GH_TOKEN` は任意です。読み取りにだけ使い、過去のコミットを実行する生成処理には渡しません。`--main` には main の完全なコミット SHA を渡します。PR をローカルで確認する場合はこの引数だけを対象の main の SHA に置き換え、`--commit` は検査対象の HEAD のままにします。

Release discovery reads all pages of the GitHub Releases API. An optional read-only `GH_TOKEN` belongs only in the discovery step. Keep it out of historical builds. Use the full main SHA for `--main`. When checking a PR locally, use its main base for this argument and keep the checked-out HEAD for `--commit`.

- [製品台帳](../eng/products.json) の接頭辞に続く `x.y.z` と `x.y.z-preview.N`（N は1以上）を対象にします。0.x も対象です。下書き、タグだけの版、製品外のタグは掲載しません。既知の製品で rc・dev、不正な版、プレリリース指定の不一致、タグ欠落、main の履歴外を検出したら停止します。
- [history.py](history.py) は製品・版・タグが指すコミットごとにキャッシュの内容を `inventory.json` と照合します。未保存の版は一時的な Git 作業ツリーで当時の生成コードから再構築します。StructuralView は当時の製品アーカイブと [版管理ツール](../products/StructuralView/website/releases.py)、他の製品は当時の `views.render_product` を使います。生成できなければ対象のコミットとツールを調べます。現行のサンプルで過去版を置き換えません。
- [生成物の検査](assemble.py) は 850 MiB の上限、通常ファイル、サイズと SHA-256、版とコミット、ローカルリンクとページ内 ID を照合します。[配信用の検査](production.py) は公開を許可したファイル、転送先、正規 URL と 404 も確認します。台帳だけでは生成元は証明できないため、信頼できる実行の成果物とキャッシュを使います。

Use the tag prefixes in the product registry and matching GitHub release channels. Stable and numbered preview releases include 0.x. Drafts and tags alone do not qualify. Missing tags, invalid product versions, channel mismatches and commits outside main block the build. Cache misses rebuild the original commit in a temporary worktree. Verify provenance separately from file hashes. Validation covers the 850 MiB limit, file inventory, revisions, local links, permitted paths, redirects and 404 recovery.

## 候補を含む統合プレビュー / Candidate preview

同じコミットで[9パッケージの品質報告](../assurance/README.md)を作り、検査済みの `artifacts/quality` を使います。CI で検査済みの報告を取得した場合は、次の `portal/site.py build` から実行できます。

Use the verified quality reports for all nine packages at the same commit. With an existing verified `artifacts/quality`, start at the site build.

```sh
python3 -B eng/integrate.py --feed artifacts/feed
python3 -B assurance/report.py build --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B assurance/report.py verify --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B portal/site.py build --previous artifacts/project --quality artifacts/quality --output artifacts/preview
python3 -B portal/site.py verify artifacts/preview
python3 -B portal/browser.py artifacts/preview --candidates
python3 -B portal/rollback.py artifacts/preview
```

`--candidates` は日英の品質一覧、候補検索、WPF 報告の版とハッシュを 1280 px で照合します。本体の4幅検査は繰り返しません。`rollback.py` は製品ごとの開発版を一時更新し、別製品の変更を保った復元を試します。公開版と本番の復旧は[配信手順](../docs/pages-route.md)に従います。

The candidate check exercises both languages at 1280 px, including the WPF report’s identity and digest. The rollback rehearsal restores one development tree while preserving a later change to another product. Production recovery goes through a reviewed PR.

## 日英の画面レビュー / Browser review

[ブラウザー検査](browser.py) はループバックの `/Immutive/` に限定し、390、768、1280、1920 px で日英のトップ、製品、API、旧版の品質報告と検索を記録します。変更前後の PNG を並べ、見出し・日本語の折返し、コードと表、キーボードのフォーカス、製品と版の識別を確認します。製品の独立ビルドを省いて案内だけを確認する場合は次を使います。

Review the before and after PNGs side by side at all four widths. Check Japanese wrapping, code and tables, keyboard focus, and the product and version identity. For a quick local check without a StructuralView build or release lookup, use the following commands.

```sh
python3 -B portal/site.py build --output artifacts/local
python3 -B portal/browser.py artifacts/local --screens artifacts/local-screens
```

- `/` キーで検索を開き、`TryCreate` や `ＩＭＭ００２` を入力します。安定版・公開プレビュー・開発版を切り替え、選択した製品、版、言語への遷移を確認します。ValueCollections 1.0.2 の報告は「旧版（非推奨）」にだけ表示します。検索語はブラウザー内で処理します。
- [トップ](landing.py) と [製品例](views.py) は日英で同じ C# を使います。型を先に示し、使用例は別ファイルに保存します。`Order` は同じ明細で `True`、変更後は `False`、`Window` は逆順で `False`、同値で `True` です。Immutability の例は IMM001 と IMM002 が各1件、修正後はどちらも消えることを実際のビルドで確認します。

Open search with `/` and check the product, channel and language of each result. Search stays in the browser. Keep type declarations and top-level statements in separate files and verify the output or diagnostics when editing examples.

## 配信後の読み取り検査 / Verify a deployment

配信した実行の成果物を `artifacts/expected` に展開し、`sha` に配信したコミットを指定します。WASM などが再ビルドで変わる場合があるため、比較元は配信したファイルに固定します。

Extract the exact deployed artifact into `artifacts/expected` and set `sha` to the deployed commit. A rebuild may change the WebAssembly bytes. The commands below read the live site.

```sh
python3 -B portal/production.py hosted artifacts/expected --commit "$sha"
python3 -B portal/browser.py artifacts/expected --published
python3 -B portal/hosted_sv.py
```

`--published` は StructuralView 同梱の本番構成だけを受け付けます。日英の転送時のクエリとフラグメント、製品間の往復、版選択と 404 を確認します。`hosted_sv.py` は [日本語](https://immutive.github.io/Immutive/StructuralView/ja/playground/) と [英語](https://immutive.github.io/Immutive/StructuralView/playground/) で値を変えて再計算します。転送先8件の疎通だけなら `python3 -B portal/live.py` を使います。

The hosted check requires a verified Pages build with StructuralView. Verify bilingual redirects, query strings and fragments, navigation, version switching and 404 recovery. The Playground check recalculates non-default inputs in both languages.
