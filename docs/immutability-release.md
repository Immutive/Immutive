# Immutive.Immutability の配布判断

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) ・ [診断の使い方](../products/Immutability/README.ja.md) ・ [共通の配布手順](release-route.md)

## 1.1.0 の配布条件

[段階更新 #484](https://github.com/Immutive/Immutive/issues/484) では、新しい既定検査を使わない 1.0.1 のソース、試用版からの移行、別プロジェクトの可変型の保持と値コピーを比較する。公開契約は従来の属性と IMM001・IMM002 を維持し、専用の名前空間で既定の検査を選べる。利用側の解析器から更新する。[移行の手順と制約](../products/Immutability/README.ja.md#101-から更新する) と [版別の検査](../products/Immutability/quality/README.ja.md#v110) を参照。

[1.1.0 のリリースノート](../releases/immutability/v1.1.0.md) とパッケージを同じコミットで照合する。推奨の更新順で診断が欠落する場合は配布しない。対象は GitHub Release のみ。対象コミット・公開結果・再取得の記録は #484 に残す。

## 旧候補 1.1.0-beta.1

[同名属性の検証 #445](https://github.com/Immutive/Immutive/issues/445)を受け、既定検査と除外を `Immutive.Immutability.ModelContracts` へ移した。1.0.1 の通常の using と using static に新しい属性を持ち込まずに、[別名で両方を指定できる](../products/Immutability/README.ja.md#101-から更新する)。公開済みの属性と診断契約を保てるため、1.1 系で進める。未公開の alpha.1 の利用者はソースを変更する。

[今回の候補](../releases/immutability/v1.1.0-beta.1.md)では[新旧の組み合わせ](../products/Immutability/quality/README.ja.md#v110-beta1)が検証対象になる。先に利用側の解析器を更新する。旧解析器で新しい DLL の除外を見落とすと、明示的な信頼指定で可変な値を保持できてしまう。安定版に進む前に、複数プロジェクトでの段階更新と旧指定の置き換えを利用者が再現できるかを確認する。公開中の版は 1.0.1。

## 旧候補 1.1.0-alpha.1

[既定検査の導入例](../products/Immutability/README.ja.md#新しい型を既定で検査する)では、編集用の型を保持するモデルに属性を付け忘れても IMM001 で保存箇所を特定できる。[日英のリリースノート](../releases/immutability/v1.1.0-alpha.1.md)と[版別の品質評価](../products/Immutability/quality/README.ja.md#v110-alpha1)は公開前の候補を対象にする。今回は公開せず、既存の安定版 1.0.1 を維持する。

[互換性の検証 #441](https://github.com/Immutive/Immutive/issues/441)で、既定検査を使わない既存コードでも、生成する属性名が競合して CS0104 になる例を確認した。元の属性を修飾すれば移行できるが、安定版で新しい属性名を固定する前に以下を確認する。

1. 公開版 1.0.1 で成功した同名属性の例を変更せずにビルドできる。従来の診断と、既定指定を追加・削除した際の対象を両 SDK で照合する。
2. 既定指定と除外の識別方法を決め、別 DLL、ジェネリック型、Purity 併用時も可変な型を信頼しないことを実パッケージで確かめる。
3. 同じ配布候補を Linux と Windows で検査する。[公開せずに試す手順](release-route.md#公開せずに試す)の結果と公開後の照合結果は区別する。

## 保守版 1.0.1

[1.0.1 の評価](../products/Immutability/quality/README.ja.md#v101)に基づき、別名経由の診断修正と ValueCollections 1.1.0 対応を GitHub Release で配布する。承認の追加はこの版だけで、両レジストリへの送信は無効。1.0.0 の互換性基準と両 OS の配布検査を維持する。再解析の 250 ms 目標は未達で、配布条件から切り離した。別途、編集中の診断を調べた [#73](https://github.com/Immutive/Immutive/issues/73) は終了した。実利用で解析器に起因する遅延を再現した場合に再開する。

## 初回安定版 1.0.0

[GitHub Release 1.0.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0) は [main 5c37f07](https://github.com/Immutive/Immutive/commit/5c37f07092774d21de2feafd80016b4d60024bd5de02bd77b99d762f43bf26c3) から公開した。[P6 の判断](https://github.com/Immutive/Immutive/issues/16#issuecomment-8030464526)と[公開 CI](https://github.com/Immutive/Immutive/actions/runs/51581614029) を参照。承認範囲はこの版の GitHub Release のみ。GitHub Packages と NuGet.org への送信は無効のまま。

- [公開前の予行](release-route.md#公開せずに試す)の後に、[Product tag release](release-route.md#公開の実行) で対象コミットを指定した。CI が両 OS の検査後にタグを作成し、添付3点を下書き時と公開後に取得して照合した。既存タグの移動や再作成は行わない。
- 公開された `Immutive.Immutability.1.0.0.nupkg` と診断例を [v1 の互換性基準](../products/Immutability/quality/README.ja.md#v100) とする。再取得したファイルの SHA-256、空の環境での導入試験、日英 Pages の動作確認は [#16](https://github.com/Immutive/Immutive/issues/16) に記録する。
- CI は `make_latest=false` を送信した。公開直後に GitHub のリポジトリ共通の `/releases/latest` を確認すると `immutability/v1.0.0` を指していた。他製品の公開でも変わり得るため、配布物は製品のタグで指定する。ドキュメントの入口は [Immutability の最新安定版](https://immutive.github.io/Immutive/Immutability/latest/ja/) を使う。

## 公開済みの Alpha 版

以下は [配布タグ](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) での検査・公開手順の記録。公開済みのタグは再作成しない。[照合結果](https://github.com/Immutive/Immutive/issues/16#issuecomment-8027337787) と [固定版ガイド](https://immutive.github.io/Immutive/Immutability/v/1.0.0-alpha.1/ja/) を参照。

**初回の一般試用版は `1.0.0-alpha.1`。** [日英のリリースノート](../releases/immutability/v1.0.0-alpha.1.md) と同じ版を検査し、4製品共通のタグを使う。対象は GitHub Releases のプレリリースのみ。GitHub Packages と NuGet.org には送信しない。公開状況と検証結果は [#16](https://github.com/Immutive/Immutive/issues/16) で確認する。

## アルファ版の準備と公開

1. **公開前**　[タグを作らない予行](release-route.md#公開せずに試す)を行う。空のキャッシュから候補を復元し、日英の README の例で `OptedIn.Items` が IMM001、`View.Items` が IMM002 になることを確認する。両方を `ImmutableArray<int>` に直すと警告が消える。ネストした型では `Job.Teams<T>.Targets` から要素型の配列を特定できることを確認する。予行物は配布しない。
2. **公開時**　[共通手順](release-route.md)に従い、main 先端、製品の版、既存タグ、Release と下書きを再確認する。公開を承認するには、[Product tag release](release-route.md#公開の実行) を `main` で手動実行し、`tag` に `immutability/v1.0.0-alpha.1`、`commit` に main 先端の完全な SHA を指定する。CI が必須検査後に先端を再確認してタグを作成する。同じタグを main 先端に作成して push する方法でも承認できる。両方は実行しない。CI は同じ配布物を Linux と Windows で検査し、下書きに添付した `release.json`、`Immutive.Immutability.1.0.0-alpha.1.nupkg`、`Immutive.Immutability.json` の3点を再取得・照合してプレリリースとして公開する。
3. **公開後**　公開元から再取得した3点を照合し、利用側での復元と診断の再現、[Pages](pages-route.ja.md) の日英の版別表示を確認する。[#16](https://github.com/Immutive/Immutive/issues/16) に候補の試験と公開後の結果を分けて記録する。初回安定版の保証範囲と互換性基準は別途判断する。

## アルファ版の検査

| 観点 | 確認の基準 |
|---|---|
| 検査対象 | `[Immutable]` のインスタンス状態を検査。可変は IMM001、未確認は IMM002、可変を優先。`[AssumeImmutable]` は利用者が引き受ける前提。全型引数・配列・既知の可変型の検査は残す。論理値の不変性の証明、所有権、任意の getter、スレッド安全性は対象外 |
| ホスト | Linux と Windows のコマンドラインで SDK 10.0.405 と 11.0.101 を個別に検査。C# 14 を使う。実 IDE と古いホストの対応は推定しない |
| 検出 | Roslyn の契約テストでコレクション、外部型、前提の適用範囲、循環、探索の境界を検査。各 SDK で単独導入と ValueCollections 同時導入の SARIF を照合する。双方で規則、行、見逃し、誤検出、重複を確認し、単独導入では識別子の範囲と全警告の経路・理由も照合する。検査例以外の検出率は未評価 |
| 原本 | 配布する nupkg を空のキャッシュに復元。ID、版、コミット、SHA-256、同梱ファイル、依存、診断結果を照合。Windows の独立ビルドと配布候補を区別する |
| ビルド負荷 | SDK 10.0.405 の Linux で40型、手書き属性を対照に順序を交替。再ビルド、無変更、対象編集、無関係な編集を各4組測定する。生成量、DLL と IL、時間と最大 RSS を比較。結果の不一致や欠測は調査し、ばらつきから一律の上限を推定しない |

公開後の追加計測では、Release から再取得した3点を同じディレクトリに置き、絶対パスを `assets` に設定する。CI の記録で `release.json` の SHA-256 を確認してから、そこに記録された品質 JSON と nupkg の SHA-256 を照合し、`Immutive.Immutability.json` の `package_diagnostics` を確認する。製品ディレクトリで次を実行し、計測結果は原本の外に保存する。

```sh
python3 -B eng/measure_build.py "$assets/Immutive.Immutability.1.0.0-alpha.1.nupkg" > build.json
```

最大 RSS は Linux 上の個々のプロセスの最大常駐メモリ。プロセス群の合計や .NET の割当量には換算しない。

## 旧候補の扱い

未公開の `1.0.0-preview.1` は廃止した。旧下書きとそこに記載したパッケージは使用しない。[旧手順](https://github.com/Immutive/Immutive/blob/b4e095ef0db4b8065c719ccdb2859d3a7fb949a1788ff3032f465f43f3663d86/docs/immutability-release.md) と [旧リリースノート](https://github.com/Immutive/Immutive/blob/b4e095ef0db4b8065c719ccdb2859d3a7fb949a1788ff3032f465f43f3663d86/releases/immutability/v1.0.0-preview.1.md) は検証履歴として参照できる。
