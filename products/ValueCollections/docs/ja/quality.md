# 版別の品質報告

[English](../en/quality.md) · [対応環境](compatibility.md) · [性能比較](benchmarks.md)

[1.1.2 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.ValueCollections-1.1.2)でパッケージの内容と検査範囲を確認できます。[同じリリース](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.2)からパッケージ、`Immutive.ValueCollections.json`、`release.json` を取得し、パッケージと品質 JSON のハッシュを `release.json` の `sha256` と `quality` にそれぞれ照合してください。品質 JSON は公開前の候補を検査した記録です。公開後のファイルの照合方法は[製品別の公開手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md)を参照してください。

## 過去の記録

1.0.2 は非推奨の旧版です。以下の記録と手順は旧版と従来の品質アーカイブ形式を対象とします。

- [1.0.2 の公開時の検証記録](../quality/1.0.2.md)に、対象ごとのテスト結果、行と分岐、公開後の検証先をまとめました。1.0.2 以前の配布物には品質報告書の ZIP はありません。
- `quality.zip` がある版では、展開して `index.html` を開いてください。検査・測定値・適用範囲と比較元を確認できます。`quality.json` は配布前の検証時点を表すため、公開後も `candidate` のままです。GitHub Release の manifest とチェックサムで実際の配布物に対応付けます。PR の成果物だけでは公開実績を示しません。
- NuGet.org では署名でファイルが変わり得ます。[公開後検証](releasing.md#公開フィードの検証)では、署名以外のエントリ、所有者、署名、Source Link、実際の利用例を別に確認します。

## 測定の読み方

整数4,096件を独立してコピーする例を Linux x64・Release で測ります。要素領域は 16,384 B で、管理領域を含む総割当の理論下限とは区別します。時間比は各組の ValueArray / ImmutableArray.CreateRange の中央値です。小さいほど短時間です。単一の操作による比較で、すべての型や使い方に適用できる性能保証ではありません。

`quality.zip` の `policy.json` が示す計測条件と実行環境に合う、`baseline.json` 内の最新の記録と比較します。割当量が増えたとき、または時間比が15%を超えて増加したときに再測定します。時間比の閾値は調査開始の目安です。基準なしは比較不能です。測定の欠落・照合不一致・承認済み上限の違反では検証を停止します。

## 再確認

モノレポの `products/ValueCollections/` から検証する場合は、同じコミットの `assurance/v1/` も取得してください。製品の `eng/quality/report.py` はこの共通実装を利用します。v1 の実行 URL は旧 ValueCollections の履歴専用です。モノレポでの再現には既定の `local` を使い、旧リポジトリの URL を新しい実行に割り当てないでください。

配布元の全資産を同じディレクトリに保存し、信頼するリリースのソースで次のコマンドを実行します。最後のコマンドは `quality.zip` 付きの版向けです。ディレクトリ名は適宜変更してください。

```sh
(cd download && sha256sum --check SHA256SUMS)
PYTHONPATH=eng python3 -c 'from pathlib import Path; from release import read_candidate; print(read_candidate(Path("download"), require_quality=True)[0])'
```

ZIP 内の `reproduce.md` に再現手順、`paired-samples.json` に各組の値があります。検証コードには対象のコミットを使います。[開発用の再計測と履歴の更新](development.md#配布候補の品質報告書)も参照してください。
