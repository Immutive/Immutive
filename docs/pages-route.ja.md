# GitHub Pages の配信と復旧

[English](pages-route.md) ・ [公開サイト](https://immutive.github.io/Immutive/ja/) ・ [生成と検査](../portal/README.ja.md) ・ [移行記録 #3](https://github.com/Immutive/Immutive/issues/3) ・ [作業記録 #7](https://github.com/Immutive/Immutive/issues/7)

**公開先は Immutive/Immutive の `/Immutive/` です。** 日英のトップ、検索、404 と4製品のドキュメントを一緒に配信します。各製品の開発版 `next/` は main から生成します。製品別の公開済み GitHub Release だけを `v/{版}/` に追加します。サイトの更新でタグやパッケージを発行することはありません。

| パス | 内容 |
|---|---|
| `/Immutive/{Product}/`、`/Immutive/{Product}/ja/` | 最新の安定版、なければ最新の公開プレビュー、最後に開発版の順で案内。 |
| `/Immutive/{Product}/next/`、`/Immutive/{Product}/v/{version}/` | 版を固定した URL。日本語は末尾に `ja/` を追加。 |
| `/Immutive/ValueCollections/report/`、`/Immutive/ValueCollections/ja/report/` | 非推奨の 1.0.2 の過去の品質報告。 |

製品名は `StructuralView`、`Invariants`、`ValueCollections`、`Immutability` です。各製品の `versions.json` で `versions[0]` が既定版、`latest` は最新安定版です。公開プレビューだけなら `latest` は `null` です。検証中のパッケージの品質候補を含む `artifacts/preview` は配信対象外です。

## 配信の起点

[統合ワークフロー](../.github/workflows/integration.yml) がサイトを生成し、[再利用する配信ワークフロー](../.github/workflows/pages-route.yml) に検査済みの `artifacts/project` を渡します。**main を選んで統合ワークフローを手動実行すると、条件が揃えば本番に反映されます。** 表示だけを確認する場合は PR またはローカル検査を使います。

| 起点 | 処理 |
|---|---|
| Pull request | 変更を検査。公開なし。 |
| Push to main | 現在の main を検査して配信。 |
| `workflow_dispatch` on main | 通知漏れや復旧後に、現在の main と公開版一覧から再生成。 |
| [製品タグの CI](../.github/workflows/release-route.yml) 成功 | 自動公開と添付の再取得を終えたら、完了通知で main から生成。標準トークンで公開した Release は次のイベントを発生させない。 |
| GitHub Release `published` | 通知の完了を `workflow_run` で受けて main から生成。 |

## 配信前後の検査

main 更新と Release の公開が重なっても、公開中の台帳との照合から配信後の確認までは一度に1件だけ実行します。同じ main のコミットでも、版一覧が古い成果物では更新できません。

1. Pages の Source は GitHub Actions、公開先は上記の URL、独自ドメインなしを確認します。`github-pages` 環境は main に制限します。公開先や権限の変更は別途判断します。
2. main の先端、同じ SHA に対する他の push CI の成功、公開先と公開中の `portal.json` を照合します。既存の各 `versions.json` と版ごとのコミットを確認し、公開済みの版の消失、同じ版の SHA の変更、GitHub Releases の再取得結果との不一致があれば配信を止めます。
3. 配信権限を持つジョブではリポジトリのコードを実行しません。公開後は配信に使った成果物で [台帳・主要ページ・ZIP・404](../portal/production.py) を照合し、日英の [4幅の操作](../portal/browser.py) と [Playground の再計算](../portal/hosted_sv.py) を確認します。実行 URL、main の SHA、台帳の SHA-256 と確認結果を記録します。

## 障害時

- 配信後の検査が失敗しても自動では戻りません。後続の配信を止め、配信した成果物と公開先の台帳・キャッシュを照合します。原因となった変更を取り消す PR を作り、CI と画面の確認後にマージします。新しい main から通常の経路で復旧し、公開後検査を再確認します。
- 版別サイトは GitHub Actions のキャッシュで再利用します。キャッシュを失った場合、[history.py](../portal/history.py) がタグに対応するコミットの生成コードから再構築します。タグや配布原本は移動、削除、上書きしません。既存版との不一致は原因を解消してから再検証します。旧 URL の維持や転送は復旧手順に含めません。[旧リポジトリの凍結](retirement.md) と旧 Pages の停止は別の操作です。

## 過去の公開記録

2026-12-23 JST の初回公開は日英の案内8ファイルに限定されていました。

- [初回公開 #21](https://github.com/Immutive/Immutive/pull/21) ・ [配信と検査成功](https://github.com/Immutive/Immutive/actions/runs/51110377457) ・ [fc9eca2](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) ・ `portal.json` SHA-256 `787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`
- [共通デザイン #24](https://github.com/Immutive/Immutive/pull/24) ・ [案内8ファイルの更新と検査成功](https://github.com/Immutive/Immutive/actions/runs/51183819163) ・ [301b79c](https://github.com/Immutive/Immutive/commit/301b79cbfa06a078f957e6cd006450aa167278279a9e8424f8acae65521ea40d) ・ `portal.json` SHA-256 `a93f05eb838eaa0a3639c4ce1656b1ec47cfb0c5df0381b79da25d0506da0a01`
- [StructuralView の移行 #26](https://github.com/Immutive/Immutive/pull/26) ・ [製品サイト同梱と検査成功](https://github.com/Immutive/Immutive/actions/runs/51187767256) ・ [d7d76dd](https://github.com/Immutive/Immutive/commit/d7d76dd8d0a67b39e4e2e92c67d904621253279c3c276273a5bbc2cac84bce22)
- [使用例とリンクの更新 #28](https://github.com/Immutive/Immutive/pull/28) ・ [配信と検査成功](https://github.com/Immutive/Immutive/actions/runs/51214097772) ・ [a7ab7c0](https://github.com/Immutive/Immutive/commit/a7ab7c03883ef8248bb0e5115ad4326c68213bb1a9f3b04fed58103d421fc04a) ・ `portal.json` SHA-256 `59bd8f64d1b2ab4ee94757f6203b510211f627a730bd35eaa8da37511c7c2001`
