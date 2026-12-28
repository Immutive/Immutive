# 旧2製品の移行記録と配布物の照合

[作業状況 #7](https://github.com/Immutive/Immutive/issues/7) ・ [開発ダッシュボード](https://immutive.github.io/Immutive/status/ja/#purposes) ・ [引継ぎ一覧](backlog.md) ・ [移行記録](transition.md)

## 移行後の保管場所

旧2製品の GitHub Release 9件と添付ファイル19件は [Immutive/Immutive の Releases](https://github.com/Immutive/Immutive/releases) から取得する。旧リポジトリへの接続も、移行用 ZIP の保管も不要。各タグは原コミットを唯一の親とする保存用コミットを指す。GitHub が自動生成するソースアーカイブから、旧 `.github/workflows/` のみを除いた。9版で延べ34件の旧CI設定を除外し、残る延べ2,398ファイルはパス・モード・内容が一致した。原コミットと当時の公開日は各 Release に記載している。パッケージ、マニフェスト、チェックサムは当時のバイト列を保持し、NuGet.org への再配布は行わない。

| 製品 | モノレポのタグ | 添付ファイル |
|---|---|---|
| StructuralView | `structuralview/v0.1.0` から `structuralview/v0.4.0` までの4版 | 各版のパッケージ、計4件 |
| ValueCollections | `valuecollections/v0.1.0-alpha.1`、`valuecollections/v1.0.0-rc.1`、`valuecollections/v1.0.0`、`valuecollections/v1.0.1`、`valuecollections/v1.0.2` | 各版のパッケージ、`release-manifest.json`、`SHA256SUMS`、計15件 |

[移行時の記録](../eng/provenance.json) の `imports` で製品名と旧タグを選び、`archive` を製品名付きタグのコミットと照合する。`target` は当時のソースのコミットで、旧パッケージとマニフェストの照合にはこの値を使う。添付ファイルの名前と SHA-256 は [照合表](../eng/cutover.json) の `assets` に記録している。たとえば [ValueCollections 1.0.0](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.0.0) の照合には、両台帳の `ValueCollections`、`v1.0.0` を使う。差異があれば、その入力を使う検証を止め、タグや添付ファイルを上書きせずに #7 に記録する。

## オフラインで確認できる記録

- [移行履歴](provenance.md) の3親マージから StructuralView 376コミット、ValueCollections 167コミットと全9タグの指すコミットをたどれる。注釈付きタグのオブジェクト ID も移行時に記録した。
- [旧2製品の原文](../evidence/legacy-transfers.json) には12件の Issue、3件の試作 PR、50コメントの本文と照合対象の属性を保管した。[移管台帳](../eng/handover.json) の原文ハッシュ、未チェック32項目、コメント ID とハッシュ、未統合の試作先端を検査する。

モノレポのルートで次を実行する。テストでは9版19件の台帳と、模擬応答による取得・検査の動作を確認する。公開ファイルの実測には次節の手順を使う。

```sh
python3 -B eng/provenance.py
python3 -B eng/handover.py
python3 -B -m unittest eng.test_provenance eng.test_retained eng.test_handover
```

## 互換性試験で使う公開ファイル

モノレポを読み取れる GitHub CLI を使う。各コマンドは指定した版の添付3件を新しいディレクトリに取得する。移行先タグ、公開状態、ファイル名、サイズ、SHA-256、元のマニフェスト、パッケージ内の製品名・版・リポジトリ・コミットを照合する。

```sh
python3 -B eng/vc_baseline.py 1.0.0 "$(mktemp -d)/release"
python3 -B eng/vc_baseline.py 1.0.2 "$(mktemp -d)/release"
```

- 1.0.0 は ValueCollections 1.x の API 互換性の基準に使う。
- 1.0.2 の検査には .NET SDK と NuGet.org への接続も必要。検索一覧に依存せず、非表示の版を版別 URL から取得する。所有者が Immutive のみであること、署名付きファイルの SHA-256、署名以外の全エントリと原本の一致、署名、埋め込み PDB、Source Link 記録、隔離した利用側の復元と診断を検査する。所有者欄の形式が変わった場合は照合を停止する。旧リポジトリの URL はパッケージに記録された文字列として照合する。

[ValueCollections の CI](../.github/workflows/vc-parity.yml) では、1.0.0 を週次・リリース前・手動の検査で使い、1.0.2 の公開版を週次で照合する。サイトの配信と復旧は [Pages の手順](pages-route.ja.md) に従う。

## 旧リポジトリの記録

[実施記録 #7](https://github.com/Immutive/Immutive/issues/7) によると、[StructuralView](https://github.com/Immutive/StructuralView) と [ValueCollections](https://github.com/Immutive/ValueCollections) は 2026-12-23 JST に GitHub でアーカイブした。当時の統合案内は [StructuralView #290](https://github.com/Immutive/StructuralView/pull/290) と [ValueCollections #108](https://github.com/Immutive/ValueCollections/pull/108) を参照。過去の削除方針は撤回した。組織プロフィールを管理する Immutive/.github は対象外。

今回の配布物の移行では旧リポジトリの削除、アーカイブ設定の変更、旧 Pages の操作は行わない。当時の凍結手順と旧コマンドは `git show ef037caa:docs/retirement.md` で参照できる。
