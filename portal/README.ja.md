# Immutive サイトの生成と検査

[English](README.md) ・ [配信と復旧](../docs/pages-route.ja.md) ・ [共通デザイン](../design/README.md) ・ [統合 CI](../.github/workflows/integration.yml)

同じ `/Immutive/` 配下に日英トップと `products/` 直下の全製品のガイドを組み立てます。配信用と品質確認用は別のディレクトリに出力します。以下のローカル手順は公開先を変更しません。

| 出力 | 用途 |
|---|---|
| `artifacts/project` | 各メジャーの最新安定版と開発版。 |
| `artifacts/preview` | 統合プレビュー。上記に開発候補の品質報告と検索を追加。 |
| `artifacts/released` | 版別キャッシュ。生成元のコミットごとに分離。 |
| `artifacts/screens` | 日英の PNG。 |

## 製品ガイドを追加する

1. `products/{製品名}/README.md` と `README.ja.md` を同時に用意します。冒頭にその製品で何ができるかを短く書きます。フォルダー名から製品を検出し、製品メニュー、[開発版一覧](https://immutive.github.io/Immutive/ja/#development)、検索に自動で追加します。サイトへの個別登録は不要です。
2. 専用の生成処理がない製品は、プロジェクト直下の `/{製品名}/next/` と `/{製品名}/next/ja/` に掲載されます。製品トップからも転送されます。任意で `API`、`Guide`、`PERFORMANCE`、`samples/Workflows/README` に同じ日英の拡張子を付けると、それぞれ `api/`、`guide/`、`performance/`、`workflows/` も生成します。ほかのファイルはリポジトリで参照します。
3. 段落、リンク、リスト、表、コードブロックが使えます。同じ節で言語を切り替えられるよう、`##` と `###` の順序と階層を日英で揃えます。片方の言語がない場合や見出しの構造が異なる場合は生成に失敗します。
4. PR で生成結果を確認します。文書だけの変更でも、main で検査を通過すると Pages に反映されます。版別の公開とパッケージ配布にはそれぞれ別の手順があります。

## ブラウザーの実行例を試す

トップの製品名は既定の版に、隣の版表示はその製品の版一覧に通じます。旧ページの復帰先 `#versions` と `#libraries` は同じ一覧を指します。アプリへのリンクと検索結果は日英の選択を `?lang=ja` または `?lang=en` で引き継ぎます。アプリの言語切替、操作案内、差分表には [共通スクリプト](../examples/app.js) と [共通スタイル](../examples/app.css) を使用します。

本番構成では同じコミットの4プロジェクトから6例を生成します。Configuration Editor、Business Data Management、Factory Simulator は各1例、Workflow Lab は3例です。製品タグや個別製品の復旧ではアプリの版を切り替えません。旧2例または3例の保存サイトも再利用・復旧できますが、新規生成では4プロジェクトすべてを必須にします。製品アーカイブの生成を省いてアプリをローカルで確認する場合は、下記の SDK と Playwright を用意し、リポジトリ直下で実行します。

```sh
python3 -B portal/site.py build --examples --output artifacts/apps
python3 -B portal/browser.py artifacts/apps --screens artifacts/app-screens
```

[SQLite の指定版](../examples/BusinessDataManagement/storage.ja.md)は npm から取得し、展開前に SHA-512 を検査します。手元の同一アーカイブは `SQLITE_WASM_TGZ` で指定できます。新規生成した合成 DB、実行時に必要なファイル、ライセンスだけを配置します。検査用の DB 取出し・失敗注入は公開しません。ブラウザー検査では使い捨てのプロファイルで設定の言語切替と、合成注文の保存・再読込を実行します。

[Factory Simulator](../examples/FactorySimulator/README.ja.md) は DB を使わず WebAssembly 内で動きます。教育用の初期例は日産48,000本です。ブラウザー検査ではツリーから充填速度を100から120にして表でも52,800本を確認し、並べ替え後の表で0を入力して直近の正常結果が保留されることを確認します。訂正、無効入力を残した言語切替、サブパス直アクセスと再読込を日英4幅で検査します。画像は初期・プレビュー・保留を分けて保存します。出力する入力からフレームまでの時間は自動操作を含み、実機入力の遅延測定ではありません。

[Workflow Lab](../examples/WorkflowLab/README.ja.md) の装置制御・データ処理・レポーティングは WebAssembly のランタイムを共有します。`examples/workflow-lab/?lang=ja&sample=device` から装置制御を開けます。`sample` に `data` または `report` を指定すると他の例を開けます。各例に独立したカードと検索結果があります。外部サービスには接続せず、再読み込みでメモリ上の状態が消えます。Factory Simulator と Workflow Lab は各プロジェクトの公開用ビルドの前に `Checks` を実行します。4プロジェクトの許可資産と SDK ペイロードのハッシュを照合し、既存のサイト全体850 MiB上限に含めます。

## 本番構成を再現する

通常の製品タグの CI が公開と添付の再取得を終えたときや、main で統合ワークフローを手動実行したときは、全製品のガイドを再生成し、検査後に GitHub Actions から配信します。PR は公開しません。main への push では、前回の保存からの差分も含めて、対象サイトがある場合だけ生成・配信します。

リポジトリ直下で、対象コミットと一致する作業ツリー、完全な Git 履歴と全タグを使います。GitHub CLI、Python 3.12、.NET SDK 10.0.405 と 11.0.101、Chromium、日本語フォント（例 Noto CJK）を用意してください。出力先はキャッシュを除き毎回新しいパスを使います。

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

[版の検出](releases_index.py) は `gh api` でモノレポの公開 Release を全ページ読みます。認証済みの GitHub CLI か、読み取り専用の `GH_TOKEN` を使います。過去のコミットを実行する生成処理には認証情報を渡しません。`--main` には main の完全なコミット SHA を渡します。PR をローカルで確認する場合はこの引数だけを対象の main の SHA に置き換え、`--commit` は検査対象の HEAD のままにします。

モノレポ移行前の9件は、[GitHub Releases](https://github.com/Immutive/Immutive/releases) で `structuralview/v0.1.0` や `valuecollections/v1.0.0` などの製品別タグを探すと、当時の説明と添付ファイルを確認できます。当時はモノレポのサイト生成処理がなかったため、タグが指すコミットを[移管記録](../eng/provenance.json)と照合し、一致した版をサイト生成と安定版への転送の対象から除外します。不一致の場合は生成を停止します。

- [版別サイトの対象製品](../eng/integration_inputs.py) では[製品台帳](../eng/products.json)の接頭辞に続く `x.y.z` と末尾に `-alpha.N`、`-beta.N`、`-rc.N`、旧形式の `-preview.N` が付く版を読み取ります（0.x を含み、N は1以上）。下書きとタグだけの版は掲載しません。不正な版、プレリリース指定の不一致、タグ欠落、main の履歴外を検出したら停止します。StateMachines と RollingStatistics のガイドは GitHub Release の有無にかかわらず `next/` だけです。
- [history.py](history.py) は製品・版・タグが指すコミットごとにキャッシュの内容を `inventory.json` と照合します。未保存の版は一時的な Git 作業ツリーで当時の生成コードから再構築します。StructuralView は当時の製品アーカイブと [版管理ツール](../products/StructuralView/website/releases.py)、他の製品は当時の `views.render_product` を使います。生成できなければ対象のコミットとツールを調べます。現行のサンプルで過去版を置き換えません。
- [生成物の検査](assemble.py) は 850 MiB の上限、通常ファイル、サイズと SHA-256、版とコミット、ローカルリンクとページ内 ID を照合します。[配信用の検査](production.py) は公開を許可したファイル、転送先、正規 URL と 404 も確認します。台帳だけでは生成元は証明できないため、信頼できる実行の成果物とキャッシュを使います。

## 変更がない製品を再利用する

配信後の検査に合格すると、[store.py](store.py) が公開サイト一式を `gh-pages` に親のない1コミットとして保存します。直前に main の先端を確認し、`--force-with-lease` で同時更新の上書きを防ぎます。`portal.json` の `commit` は組み立て時のコミット、`nextCommits` は各製品の `next/` の生成元、`releases` は版番号とタグが指すコミットの対応です。開発側のソース履歴とリリースタグは保持します。

Immutability だけを更新する例です。先に上記の手順で最新の `artifacts/releases.json` を取得します。CI の[変更判定](../eng/integration_inputs.py)は、保存済みの台帳と公開中の台帳が一致し、生成元が HEAD の履歴にあり、他の4製品の生成に使う入力に影響がないことを確認します。手元では最新の `origin/gh-pages` を取得し、同じ条件を確認してから以下を実行します。初回や共通部分を変更した場合は上記の全体ビルドを使います。

```sh
set -eu
lease=$(git rev-parse --verify refs/remotes/origin/gh-pages)
LEASE="$lease" python3 -B eng/integration_inputs.py --extract
env -u GH_TOKEN -u GITHUB_TOKEN python3 -B portal/site.py build \
  --reuse-site artifacts/reused --reuse-product StructuralView \
  --reuse-product Invariants --reuse-product ValueCollections --reuse-product Purity \
  --cache artifacts/released --releases artifacts/releases.json --output artifacts/partial
python3 -B portal/production.py verify artifacts/partial --commit "$(git rev-parse HEAD)"
```

前回の配信物全体を検査し、公開済みの版の欠落やタグの移動を検出したら停止します。共通のトップ、検索、転送先は新しい出力先で再生成します。StructuralView の変更や同製品の新版公開時は `--reuse-product StructuralView` を、全体ビルドの手順で用意した `--sv-archive artifacts/snapshot` に置き換えます。`--previous` はローカルのプレビューと復旧演習に限ります。

各メジャー（0.x を含む）の最新安定版だけをタグから生成します。旧安定版とマイナー別の URL は同じメジャーの最新版へ、プレリリースは開発版へ転送します。現行ルートの言語、クエリ、フラグメントを維持します。旧版のダウンロードや廃止ページは転送対象外です。品質報告書は各 GitHub Release に保持し、[パッケージ別の一覧](https://immutive.github.io/Immutive/ja/reports/)から参照できます。StructuralView の API には宣言を照合できた版を表示し、系列の初版を確認できる場合だけ導入版を示します。

## 候補を含む統合プレビュー

CI では毎週日曜 04:40 JST の統合試験で候補の検査と復旧演習を行います。この実行では配信も `gh-pages` の更新も行いません。

同じコミットで[統合フィード全体の品質報告](../assurance/README.ja.md)を作り、検査済みの `artifacts/quality` を使います。CI で検査済みの報告を取得した場合は、次の `portal/site.py build` から実行できます。

```sh
export CI=true ContinuousIntegrationBuild=true
python3 -B eng/integrate.py --feed artifacts/feed
python3 -B assurance/report.py build --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B assurance/report.py verify --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B portal/site.py build --previous artifacts/project --quality artifacts/quality --output artifacts/preview
python3 -B portal/site.py verify artifacts/preview
python3 -B portal/browser.py artifacts/preview --candidates
python3 -B portal/rollback.py artifacts/preview
```

`--candidates` は日英の品質一覧、候補検索、WPF 報告の版とハッシュを 1280 px で照合します。本体の4幅検査は繰り返しません。`rollback.py` は製品ごとの開発版を一時更新し、別製品の変更を保った復元を試します。公開版と本番の復旧は[配信手順](../docs/pages-route.ja.md)に従います。

## 日英の画面レビュー

[ブラウザー検査](browser.py) はループバックの `/Immutive/` に限定し、390、768、1280、1920 px で日英のトップ、製品、API、旧版の品質報告と検索を記録します。変更前後の PNG を並べ、見出し・日本語の折返し、コードと表、キーボードのフォーカス、製品と版の識別を確認します。製品の独立ビルドを省いて案内だけを確認する場合は次を使います。

```sh
python3 -B portal/site.py build --output artifacts/local
python3 -B portal/browser.py artifacts/local --screens artifacts/local-screens
```

- `/` キーで検索を開き、`TryCreate` や `ＩＭＭ００２` を入力します。安定版・公開プレビュー・開発版を切り替え、選択した製品、版、言語への遷移を確認します。ValueCollections 1.0.2 の報告は「旧版（非推奨）」にだけ表示します。検索語はブラウザー内で処理します。
- [トップ](landing.py) と [製品例](views.py) は日英で同じ C# を使います。型を先に示し、使用例は別ファイルに保存します。`Order` は同じ明細で `True`、変更後は `False`、`Window` は逆順で `False`、同値で `True` です。Immutability の例は IMM001 と IMM002 が各1件、修正後はどちらも消えることを実際のビルドで確認します。

## 配信後の読み取り検査

配信した実行の `verified-project-*` 成果物（30日間保持）を `artifacts/expected` に展開し、`sha` に配信元の main の SHA を指定します。配信後の検査や保存に失敗した場合は、`gh-pages` に前回の内容が残ることがあります。WASM などが再ビルドで変わる場合があるため、比較元は配信したファイルに固定します。

```sh
python3 -B portal/production.py hosted artifacts/expected --commit "$sha"
python3 -B portal/browser.py artifacts/expected --published
python3 -B portal/hosted_sv.py
```

`--published` は StructuralView 同梱の本番構成だけを受け付けます。日英の転送時のクエリとフラグメント、製品間の往復、版選択と 404 を確認します。`hosted_sv.py` は [日本語](https://immutive.github.io/Immutive/StructuralView/ja/playground/) と [英語](https://immutive.github.io/Immutive/StructuralView/playground/) で値を変えて再計算します。転送先8件の疎通だけなら `python3 -B portal/live.py` を使います。
