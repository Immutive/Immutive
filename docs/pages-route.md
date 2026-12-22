# GitHub Pages の切替と復旧

[移行記録](https://github.com/Immutive/Immutive/issues/3) ・ [サイト生成と検査](../portal/README.md) ・ [公開ワークフロー](../.github/workflows/pages-route.yml)

## 公開範囲

**初回の公開先は [日英の製品案内](https://immutive.github.io/Immutive/ja/)**（Immutive/Immutive の `/Immutive/`）。2026-12-23 JST に初回分のみ承認。[作業記録 #7](https://github.com/Immutive/Immutive/issues/7) で対象と結果を追跡する。通常のマージでは配信しない。

| 対象 | 生成内容 | 公開の扱い |
|---|---|---|
| `--project` | モノレポの案内。日英トップ、検索、404、CSS、検証用台帳の計8ファイル | 初回公開対象。初期は検索エンジン向けの `noindex` を維持 |
| `--companion` | 組織ルート用。404 から `/` と `/ja/` に戻る | 検証用。プロジェクト用の検査で拒否 |
| 統合プレビュー | 開発候補、品質記録、旧サイトを含む検証用出力 | Pages に送信しない |
| [旧 StructuralView](https://immutive.github.io/StructuralView/) | 製品の版、旧リンク、Invariants、Playground | 旧プロジェクトが引き続き所有。新しい案内からリンクする |

新しい入口は [ValueCollections 1.0.2](https://github.com/Immutive/ValueCollections/releases/tag/v1.0.2) の公開版、日英 API と品質報告を指す。StructuralView と Invariants は既存ガイドに案内する。この段階で旧サイトの内容・ホストは移さない。組織ルートを選ぶ場合はホストの用意、公開権限と制御の設計を先に行う。このワークフローから別のホストには配信できない。

## 公開前に確認すること

1. 旧サイトと新しい公開先の所有者、現在の公開物、設定、稼働中のデプロイと復帰先を照合する。既存の別サイトや独自ドメインと競合する場合は停止する。既に公開している場合は直前の正常なコミット、`portal.json` の SHA-256 と実行 URL を控える。
2. モノレポの Pages の Source が GitHub Actions で、`github-pages` 環境が main に限定され、承認運用に合うことを確認する。設定や権限の変更は別途判断する。ワークフロー自体は設定を作成・変更しない。
3. main への対象変更の push と手動リハーサルでは、`inspect` が Pages API と公開 URL を読み取る。設定照合の `matched` と HTTP の状態は別項目。`unverified` は未確認、`mismatch` は公開元か URL が異なる。
4. 対象 main の統合 CI、製品別検査、[Immutive project Pages](https://github.com/Immutive/Immutive/actions/workflows/pages-route.yml) の結果を確認する。PR、通常の push、手動実行の `publish_sha` 空欄はいずれも公開せず、[共通デザイン](../design/README.md) の日英表示・検索・幅390/768/1280/1920 px・404の復帰を Chromium で検査する。

ローカルで再現する場合は、[ブラウザー試験の依存](../portal/README.md) を導入してから次を実行する。生成先には存在しないディレクトリを選ぶ。

```sh
python3 -B -m unittest discover -s portal -v
python3 -B portal/site.py build --project --output artifacts/project
python3 -B portal/site.py verify --project artifacts/project
python3 -B portal/browser.py artifacts/project
python3 -B portal/live.py
```

最後のコマンドだけが外部サイトを読む。この段階では新しい入口の HTTP 404 は未開設として記録する。

## 公開当日

[初回公開 #21](https://github.com/Immutive/Immutive/pull/21) の [配信と検査](https://github.com/Immutive/Immutive/actions/runs/51110377457) は成功。復帰用の [公開コミット](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) と、配信台帳 `portal.json` の SHA-256（`787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`）を保存した。初回専用の配信条件は終了。以降は手動実行のみ。

1. 公開先と対象の承認後にのみ、上記のワークフローで main を選び、対象コミットの完全な SHA を `publish_sha` に指定する。入力値だけでは承認記録の代わりにならない。再実行による再配信は行わない。
2. 読み取り専用ジョブが検査した同一ディレクトリだけを Pages に渡す。既存の8経路を照合し、環境承認の待機後に公開先 URL、最新の main と統合 CI の成功を再確認する。デプロイ権限を持つジョブでは製品コードを実行しない。
3. 公開後は自動で配信中の8ファイルを照合し、存在しない深い URL が実際に HTTP 404 と正しい復帰ページを返すことを確認する。日英検索、旧 URL も再検査する。同じコミットから作った検証用出力で次の読み取り専用検査を再実行できる。

```sh
python3 -B portal/live.py --project artifacts/project
python3 -B portal/browser.py artifacts/project --published
python3 -B portal/hosted_sv.py
```

4. 最後の検査は実ホストの [日本語 Playground](https://immutive.github.io/StructuralView/ja/playground/) と [英語 Playground](https://immutive.github.io/StructuralView/playground/) で C# の再計算、旧 URL のクエリとフラグメント、版選択を確認する。初回時点の公開版は next のみで、版選択が無効になることを確認した。安定版追加後は next との往復を検査する。実行 URL、SHA、結果を移行記録に残す。

## 障害時とアーカイブ条件

- 公開後の検査失敗は自動復帰を意味しない。追加公開を止め、キャッシュと配信内容を再照合する。初回で復帰版がない場合は新しい入口だけを取り下げる。既存版がある場合は直前の正常な入口を復元する PR を作り、内容の SHA-256 を照合した後に新しい main から再承認・再公開する。旧サイトの設定やタグは変更しない。
- 旧サイトの [版履歴](https://github.com/Immutive/StructuralView/tree/sv-pages-archive) は main と別のブランチ。保管時は先端を記録し、[アーカイブの組み立てと復帰試験](../portal/README.md) で版、検索、WASM、ダウンロードを確認する。先端が検証済みの版から動いた場合は新しい版で再検査する。
- 新しい入口の成功だけでは旧リポジトリを停止できない。`/StructuralView/` とその配下の URL、履歴、ダウンロードが維持されること、保守・再公開の経路があることを確認するまで旧 Pages とその復旧経路を維持する。旧サイトの移管、旧 CI 停止、アーカイブはいずれも別の判断とする。
