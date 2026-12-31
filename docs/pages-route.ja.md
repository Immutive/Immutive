# GitHub Pages の配信と復旧

[English](pages-route.md) ・ [公開サイト](https://immutive.github.io/Immutive/ja/) ・ [生成と検査](../portal/README.ja.md) ・ [移行記録 #3](https://github.com/Immutive/Immutive/issues/3) ・ [作業記録 #7](https://github.com/Immutive/Immutive/issues/7)

**GitHub Actions から Immutive/Immutive の `/Immutive/` に配信します。** 日英のトップ、検索、404 と `products/` 直下の全製品のガイドを一緒に配信します。配信後の検査に合格したサイト一式を、次回の再利用に備えて `gh-pages` に保存します。サイトの更新でタグやパッケージを発行することはありません。

| パス | 内容 |
|---|---|
| `/Immutive/{Product}/`、`/Immutive/{Product}/ja/` | 最新安定版、なければ開発版へ転送。 |
| `/Immutive/{Product}/next/`、`/Immutive/{Product}/v/{version}/` | 順に main から生成した開発版とリリースタグから生成した固定版。日本語は末尾に `ja/` を追加。 |
| `/Immutive/{Product}/latest/`, `/Immutive/{Product}/v1/` | 製品全体または 1.x の最新安定版へ転送。 |
| `/Immutive/examples/configuration-editor/`、`/Immutive/examples/business-data-management/` | main の設定編集と受注管理をブラウザーで試す。合成データ専用。製品の固定版・復旧対象とは独立。 |
| `/Immutive/ValueCollections/report/`、`/Immutive/ValueCollections/ja/report/` | 非推奨の 1.0.2 の過去の品質報告。 |

各メジャー（0.x を含む）の最新安定版だけをタグから生成します。旧安定版とマイナー別の URL は同じメジャーの最新版へ、プレリリースは開発版へ転送します。現行ルートの言語、クエリ、フラグメントを維持します。旧版のダウンロードや廃止ページは転送対象外です。品質報告書は各 GitHub Release に保持し、[パッケージ別の一覧](https://immutive.github.io/Immutive/ja/reports/)から参照できます。StructuralView の API には宣言を照合できた版を表示し、系列の初版を確認できる場合だけ導入版を示します。

`{Product}` は `products/` 直下のフォルダー名です。版別サイトを持つのは `StructuralView`、`Invariants`、`ValueCollections`、`Immutability`、`Purity` です。各製品の `versions.json` で `versions[0]` が既定版、`latest` は最新安定版です。安定版がなければ `latest` は `null` です。検証中のパッケージの品質候補を含む `artifacts/preview` は配信対象外です。[開発中のほかの製品](https://immutive.github.io/Immutive/ja/#development)にも、main の[日英の文書](../portal/README.ja.md#製品ガイドを追加する)から Pages に `next` のガイドを生成します。文書だけの変更も配信対象です。RollingStatistics の公開プレビューには配布物のリンクもあります。[GitHub Release](release-route.md) のパッケージに日英 README を同梱し、品質報告を添付します。

Purity の[安定版](https://immutive.github.io/Immutive/Purity/ja/)と[開発版](https://immutive.github.io/Immutive/Purity/next/ja/)はそれぞれ `ja/` の後ろに `api/` を加えると属性と診断、`guide/` を加えると実行例と制約を読めます。英語では `ja/` を省きます。初回安定版はサイトの追加前に公開したため、`purity/v1.0.0` にある README、API、Guide を読み取ります。main の変更は `next` に反映します。

モノレポ移行前の StructuralView 4件と ValueCollections 5件は、[GitHub Releases](https://github.com/Immutive/Immutive/releases) で当時の説明と配布物を確認できます。[版の検出](../portal/releases_index.py)で各タグを[旧CI定義だけを除いた保存用コミット](../eng/provenance.json)と照合し、サイトの版一覧と転送先から除外します。タグの移動を検出した場合は生成を停止します。

言語リンクにはヘッダーの表示時点で URL の節名を反映し、検索スクリプトの読み込み中に別の節に移っても追従します。旧版には配信用コピーの共通ヘッダーに同じ処理を加えます。タグのソース、保存済みアーカイブ、本文、配布物は変更しません。

## 配信の起点

[統合ワークフロー](../.github/workflows/integration.yml) がサイトを生成し、[再利用する配信ワークフロー](../.github/workflows/pages-route.yml) に検査済みの `artifacts/project` を渡します。**main を選んで統合ワークフローを手動実行すると、条件が揃えば本番に反映されます。** 表示だけを確認する場合は PR またはローカル検査を使います。

| 起点 | 処理 |
|---|---|
| Pull request | 影響を受ける製品サイトを生成・検査。対象がなければ省略。公開なし。 |
| Push to main | 前回の保存以降の変更も含めて対象を判定。生成が必要な場合に限り検査後に配信。 |
| 週次、日曜 04:40 JST（土曜 19:40 UTC） | 全製品のガイドと12パッケージを再生成。混合版、候補の品質報告、製品別の復旧を検査し、リリースの予行を実施。配信とブランチ更新はなし。 |
| `workflow_dispatch` on main | 現在の main と公開版一覧から全製品のガイドを再生成し、検査後に配信。週次のパッケージ統合試験は別途実施。 |
| [Product tag release](../.github/workflows/release-route.yml) からの通知（手動実行・製品タグの push） | 公開後に添付を再取得して照合し、`repository_dispatch` の `product-release-verified` を送信。main で公開版一覧とタグを再取得し、全サイトを再生成。製品タグは該当する固定版の生成元。 |
| GitHub Release `published` | [通知](../.github/workflows/pages-release.yml)の成功を `workflow_run` で受けて main から全サイトを再生成。 |

通知の送信に失敗した場合や、更新が起動しない場合は、公開済みの版と添付を確認し、[サイトのワークフロー](https://github.com/Immutive/Immutive/actions/workflows/integration.yml)を main で手動実行します。製品を再公開する必要はありません。

## 製品別の再利用

`docs/experiments/` のうち、生成処理が参照しない[既知の実験](../eng/integration_inputs.py)だけの変更では、製品の検査を維持し、Pages の再生成を省きます。main で前回の配信以降にサイトの変更が残っていれば一緒に反映します。新しい実験ディレクトリとルートの `examples/` は引き続き全製品のサイトを生成します。実験を公開物の入力に使い始めるときは、同じ PR で対象を除外一覧から外してください。

PR と main への push では、[変更判定](../eng/integration_inputs.py)で変更パスを調べ、保存済みの `portal.json` と公開中の台帳を照合します。前回の組み立てと各製品の生成元のコミットを履歴で確認し、その製品の生成元から変更の影響がない場合に `next/` を再利用します。StructuralView の配布用ソース ZIP には Invariants も含まれるため、両製品が対象になる変更があります。削除は元のパス、移動は新旧の両パスで対象を判定します。共通の生成処理の変更、範囲不明の変更、初回で保存済みサイトがない場合は全体を生成します。

サイトを生成する場合は、入力ファイル全体を検査し、共通のナビゲーションと検索を再生成して、組み立てたサイトを Chromium で検査します。StructuralView を再生成する PR と週次実行では、同じ成果物に対して製品側のブラウザー試験もすべて行います。

## 配信前後の検査

main 更新と Release の公開が重なっても、公開中の台帳との照合から配信後の確認までは一度に1件だけ実行します。同じ main のコミットでも、版一覧が古い成果物では更新できません。

1. Pages の Source は GitHub Actions、公開先は上記の URL、独自ドメインなしを確認します。`github-pages` 環境は main に制限します。公開先や権限の変更は別途判断します。
2. main の先端、同じ SHA に対する他の push CI の成功、公開先と公開中の `portal.json` を照合します。既存の各 `versions.json` と版ごとのコミットを確認し、公開済みの版の消失、同じ版の SHA の変更、GitHub Releases の再取得結果との不一致があれば配信を止めます。
3. 配信権限を持つジョブではリポジトリのコードを実行しません。公開後は配信に使った成果物で [台帳・主要ページ・ZIP・404](../portal/production.py) を照合し、日英の [4幅の操作](../portal/browser.py) と [Playground の再計算](../portal/hosted_sv.py) を確認します。実行 URL、main の SHA、台帳の SHA-256 と確認結果を記録します。
4. 配信後の検査に合格してから、別の[保存ジョブ](../portal/store.py)が同じ成果物を再検査し、`gh-pages` を親のない1コミットに置き換えます。直前に main の先端を確認し、組み立て前の `gh-pages` の先端を `--force-with-lease` に指定して同時更新を保護します。

main の push が待機中、配信直前、保存直前に後続の push に追い越された場合、子孫関係と実行中または待機中の後続サイト処理を確認して旧処理を省略します。実行要約の Superseded から後続の実行を開き、配信・保存の結果を別に確認してください。後続は最後の保存地点からの差分も含めます。履歴の分岐、引継ぎ先の不明、保存競合は失敗です。手動実行と Release 通知は同じ引継ぎを保証できないため対象外です。

## 障害時

- 配信後の検査や保存が失敗しても、すでに公開されたサイトは自動では戻りません。後続の配信を止め、配信した成果物（30日間保持）、公開中の `portal.json`、`gh-pages` を照合します。原因となった変更を取り消す PR を作り、レビュー後にマージして、新しい main で配信と検査を確認します。
- 同時更新で保存を拒否された場合は、再試行の前に最新の実行結果を確認します。通知漏れや保存内容のずれがあれば、原因を解消して現在の main で統合ワークフローを手動実行します。ブランチの履歴やコミットの識別情報が想定外なら処理は停止します。競合の検査を外したり、古いサイト一式で後続の公開版を上書きしたりしません。
- 全体ビルドで版別キャッシュがない場合は、[history.py](../portal/history.py) がタグに対応するコミットの生成コードから再構築します。タグや配布原本は移動、削除、上書きしません。復旧にはモノレポだけを使います。[旧リポジトリの凍結](retirement.md) と旧 Pages の停止は別の操作です。

## 過去の公開記録

2026-12-23 JST の初回公開は日英の案内8ファイルに限定されていました。

- [初回公開 #21](https://github.com/Immutive/Immutive/pull/21) ・ [配信と検査成功](https://github.com/Immutive/Immutive/actions/runs/51110377457) ・ [fc9eca2](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) ・ `portal.json` SHA-256 `787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`
- [共通デザイン #24](https://github.com/Immutive/Immutive/pull/24) ・ [案内8ファイルの更新と検査成功](https://github.com/Immutive/Immutive/actions/runs/51183819163) ・ [301b79c](https://github.com/Immutive/Immutive/commit/301b79cbfa06a078f957e6cd006450aa167278279a9e8424f8acae65521ea40d) ・ `portal.json` SHA-256 `a93f05eb838eaa0a3639c4ce1656b1ec47cfb0c5df0381b79da25d0506da0a01`
- [StructuralView の移行 #26](https://github.com/Immutive/Immutive/pull/26) ・ [製品サイト同梱と検査成功](https://github.com/Immutive/Immutive/actions/runs/51187767256) ・ [d7d76dd](https://github.com/Immutive/Immutive/commit/d7d76dd8d0a67b39e4e2e92c67d904621253279c3c276273a5bbc2cac84bce22)
- [使用例とリンクの更新 #28](https://github.com/Immutive/Immutive/pull/28) ・ [配信と検査成功](https://github.com/Immutive/Immutive/actions/runs/51214097772) ・ [a7ab7c0](https://github.com/Immutive/Immutive/commit/a7ab7c03883ef8248bb0e5115ad4326c68213bb1a9f3b04fed58103d421fc04a) ・ `portal.json` SHA-256 `59bd8f64d1b2ab4ee94757f6203b510211f627a730bd35eaa8da37511c7c2001`
