# GitHub Pages の切替と復旧

[移行記録](https://github.com/Immutive/Immutive/issues/3) ・ [サイト生成と検査](../portal/README.md) ・ [公開ワークフロー](../.github/workflows/pages-route.yml)

## 公開範囲

**[日英の製品案内](https://immutive.github.io/Immutive/ja/) と [StructuralView](https://immutive.github.io/Immutive/StructuralView/) を Immutive/Immutive から一緒に配信する。** 公開は承認済みの main の SHA を指定した手動実行に限る。[作業記録 #7](https://github.com/Immutive/Immutive/issues/7) で対象と結果を追跡する。通常のマージでは配信しない。

| 対象 | 生成内容 | 公開の扱い |
|---|---|---|
| `/Immutive/` | 日英トップ、検索、404、CSS、検証用台帳の計8ファイル | 製品案内の `noindex` を維持 |
| `/Immutive/StructuralView/` | 版別サイト、Invariants のガイド、API、検索、Playground、ダウンロード | 製品案内に追加する唯一の製品サイト。移行時は開発版 `next/` のみ |
| `--companion` | 組織ルート用。404 から `/` と `/ja/` に戻る | 検証用。プロジェクト用の検査で拒否 |
| 統合プレビュー | 開発候補、品質記録、旧サイトを含む検証用出力 | Pages に送信しない |
| [旧 StructuralView](https://immutive.github.io/StructuralView/) | 旧プロジェクトが所有する既存の公開物 | 廃止対象。転送と URL 維持は要件外 |

製品案内から StructuralView、Invariants、Playground へは新しいパスを使う。ValueCollections はモノレポの実行例と API に誘導し、非推奨の 1.0.2 の報告は過去の検証として区別する。未公開製品や統合プレビューの品質記録を配信物に混ぜない。

## 公開前に確認すること

1. モノレポの公開先の所有者、現在の公開物、設定、稼働中のデプロイと復帰先を照合する。既存の別サイトや独自ドメインと競合する場合は停止する。既に公開している場合は直前の正常なコミット、`portal.json` の SHA-256 と実行 URL を控える。
2. モノレポの Pages の Source が GitHub Actions で、`github-pages` 環境が main に限定され、承認運用に合うことを確認する。設定や権限の変更は別途判断する。ワークフロー自体は設定を作成・変更しない。
3. main への対象変更の push と手動リハーサルでは、`inspect` が Pages API と公開 URL を読み取る。設定照合の `matched` と HTTP の状態は別項目。`unverified` は未確認、`mismatch` は公開元か URL が異なる。
4. 対象 main の統合 CI、製品別検査、[Immutive project Pages](https://github.com/Immutive/Immutive/actions/workflows/pages-route.yml) の結果を確認する。PR、通常の push、手動実行の `publish_sha` 空欄はいずれも公開せず、[共通デザイン](../design/README.md) の日英表示・検索・幅390/768/1280/1920 px・404の復帰を Chromium で検査する。

ローカルでは [生成と検査の手順](../portal/README.md) に従い、製品案内と製品サイトの相互遷移を確認する。`portal/site.py build --project` 単独で生成する8ファイルは、移行前の案内を検証するための出力。新しい配信では [公開物の検査](../portal/production.py) で製品サイトを含む台帳、対象コミット、版、許可したファイルと正規 URL を照合する。

## 公開記録

2026-12-23 JST に製品案内の8ファイルに限って初回公開を承認。[初回公開 #21](https://github.com/Immutive/Immutive/pull/21) の [配信と検査](https://github.com/Immutive/Immutive/actions/runs/51110377457) は成功。復帰用の [公開コミット](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) と、配信台帳 `portal.json` の SHA-256（`787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`）を保存した。初回専用の配信条件は終了。

[共通デザイン #24](https://github.com/Immutive/Immutive/pull/24) の [初回更新と公開後検査](https://github.com/Immutive/Immutive/actions/runs/51183819163) は成功。[公開コミット 301b79c](https://github.com/Immutive/Immutive/commit/301b79cbfa06a078f957e6cd006450aa167278279a9e8424f8acae65521ea40d) の `portal.json` の SHA-256 は `a93f05eb838eaa0a3639c4ce1656b1ec47cfb0c5df0381b79da25d0506da0a01`。この時点では製品案内の8ファイルだけを配信し、StructuralView へのリンクは旧 URL を使用した。

## 公開当日

1. 公開先と対象の承認後にのみ、上記のワークフローで main を選び、対象コミットの完全な SHA を `publish_sha` に指定する。入力値だけでは承認記録の代わりにならない。再実行による再配信は行わない。
2. 読み取り専用ジョブで製品案内の8ファイルと `StructuralView/` 配下の公開物を検査し、同じディレクトリだけを Pages に渡す。環境承認の待機後に公開先 URL、最新の main と統合 CI の成功を再確認する。デプロイ権限を持つジョブでは製品コードを実行しない。
3. 公開後は配信に使った成果物を基準に、案内の8ファイル、製品の主要ページ、版情報、サンプルとソースの ZIP を照合する。`/Immutive/` と `/Immutive/StructuralView/` 配下の存在しない深い URL が HTTP 404 と共通の復帰ページを返すことを確認する。公開先の製品サイトで日英の検索、言語切替、ガイド、ダウンロード、転送時のクエリとフラグメントを確認する。
4. 新サイトの [日本語 Playground](https://immutive.github.io/Immutive/StructuralView/ja/playground/) と [英語 Playground](https://immutive.github.io/Immutive/StructuralView/playground/) で C# の再計算と版選択を確認する。移行時は `next` のみで、版選択は無効。安定版追加後は `next` との往復を検査する。実行 URL、SHA、結果を移行記録に残す。

## 障害時と旧サイトの廃止

- 公開後の検査失敗は自動復帰を意味しない。追加公開を止め、キャッシュと配信内容を再照合する。直前の正常な配信内容を復元する PR を作り、対象と SHA-256 を照合した後に新しい main から再承認・再公開する。

- 2026-12-23 JST の方針変更により、旧プロジェクトの URL とリダイレクトの維持を終了条件から外した。復旧にはモノレポの正常な配信を使う。[旧リポジトリの凍結](retirement.md)と旧 Pages の停止は別に扱う。
