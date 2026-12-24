# 移行時の属性解決と Analyzer の共存

検証スクリプトはチェックアウトした製品の版を参照する。Alpha の結果を追試するには [配布タグ](https://github.com/Immutive/Immutive/tree/immutability/v1.0.0-alpha.1) を使用する。

2026-12-24、[b4e095e](https://github.com/Immutive/Immutive/commit/b4e095ef0db4b8065c719ccdb2859d3a7fb949a1788ff3032f465f43f3663d86) の実パッケージを Linux x64 の C# 14 で検査。SDK 10.0.405（net10.0）と 11.0.101（net11.0）で各13条件を試した。各条件で新規プロジェクトと空の NuGet キャッシュを使い、ビルド終了コード、診断 ID・重大度・行は全26件で期待と一致した。各 SDK でビルド成功8件、意図したエラーによる失敗5件。対象は CLI によるコンパイルで、IDE と実行時の挙動は含まない。

## 旧属性の移行

[試作](../../../eng/poc-imm/Program.cs) と同じグローバルな `ImmutableAttribute` が残っていると、次の例は無警告でビルドに成功する。`[Immutable]` が旧属性を参照し、Immutive の検査対象から外れる。

```csharp
using Immutive.Immutability;
sealed class ImmutableAttribute : System.Attribute {}
[Immutable] sealed record Probe(double[] Data);
```

1. 移行中に旧属性が残る箇所では `[global::Immutive.Immutability.ImmutableAttribute]` を明示する。上の配列に対して IMM001 が出る。
2. 旧属性を削除し、他の同名属性がスコープにない場合に短い表記へ戻す。再度 IMM001 を確認する。
3. 配列を `System.Collections.Immutable.ImmutableArray<double>` に変更し、診断が消えることを確認する。

## 同居時の結果

| 組み合わせ | 観測 |
|---|---|
| Apex.Analyzers.Immutable 1.2.7 | Immutive の名前空間だけをインポートすると Probe に IMM001。`using System;` も指定すると [Apex の属性](https://github.com/dbolin/Apex.Analyzers/blob/master/Immutable/Apex.Analyzers.Immutable.Attributes/ImmutableAttribute.cs)（原文 `namespace System`）と競合し、短い属性名は CS0104。 |
| Protomorphine.ImmutableAnalyzer 1.0.1 | 両方の名前空間をインポートすると CS0104。属性を完全修飾すると、Immutive の配列に IMM001（警告）、Protomorphine の setter に IM0002（エラー）。 |
| Invariants 0.4.0 と StructuralView 0.4.0 | 3製品を同時に参照し、`[Immutable]` を付けた2型で生成された `Window.Create` と `Sample.StructureSchema.Read` を使うコードがコンパイルできた。同じプロジェクト内の Probe だけに IMM001。 |

Apex と Immutive の属性を完全修飾すると、名前の競合は解消する。一方、同じファイルで両方の IMM001・IMM002 に別々の重大度を設定できなかった。[比較時の診断規則](../../alpha/comparison.ja.md)を参照。

| 両 ID に対する .editorconfig 設定 | Apex のフィールドと setter | Immutive の配列と object | ビルド |
|---|---|---|---|
| 既定 | エラー2件 | 警告2件 | 失敗 |
| warning | 警告2件 | 警告2件 | 成功 |
| error | エラー2件 | エラー2件 | 失敗 |
| none | 0件 | 0件 | 成功 |

移行時に `none` を指定すると両製品の警告が消える。Apex との併用は避け、既存の ID ごとの設定も確認する。

## 再実行

[比較手順](../../alpha/comparison.ja.md#再実行) と同じ4ファイルに、同じソースから作成した `Immutive.Invariants.0.4.0.nupkg` と `Immutive.StructuralView.0.4.0.nupkg` を加える。製品ディレクトリから `python3 -B experiments/hosts/coexistence/check.py "$feed"` を実行する。競合3ファイルは SHA-256 を固定している。今回の Immutive.Immutability 1.0.0-alpha.1 の SHA-256 は `bf6685ab7cf9697e4ccc588917c93f60893abed25ce6af57459a2c665f4aeda1`。
