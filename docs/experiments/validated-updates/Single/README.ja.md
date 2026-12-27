# TryWith で「省略」と「ゼロに戻す」を区別する

[#15 の再評価](https://github.com/Immutive/Immutive/issues/15#issuecomment-8133095115) 用の隔離実験。ここでの `TryWith` は製品には含まれない。単一の確定済みモデルから一部の値だけを変える場合を試す。[階層の更新](../report.ja.md)や保存処理は対象外。

## どんな違いがあるか

引当済み3個を0個に戻す。従来のファクトリには、変更しない在庫数と注文数も渡す。

```csharp
var stock = Allocation.Create(8, 3, 2);
Allocation.TryCreate(OnHand: stock.OnHand, Reserved: default, Quantity: stock.Quantity,
    out var direct, out var errors);

// 試作。省略した在庫数と注文数は、その都度 stock から取る。
stock.TryWith(new() { Reserved = default }, out var reset, out var issues);
stock.TryWith(default, out var retained, out _); // 全項目を省略。引当済みは3個のまま
```

[過去の試作](https://github.com/Immutive/Immutive/issues/15#issuecomment-8096384787)では、型なしの `default` が省略と同じ意味になった。今回は [生成器](Generator/Changes.cs) が代入の有無と値を別に持つ。初期化子の代入でのみ指定済みになり、0 や null もそのまま渡せる。原本がなければ全指定でも一部指定でも拒否する。拡張メソッドで全項目を揃え、既存の `TryCreate` で一度だけ確定する。部分変更ごとには検証しない。

## 比較と判定

[比較コード](Checks.cs) は設定・受注・工場の実モデルを直接コンパイルする。受否、結果全体、違反のコード・対象とその順を通常のファクトリと照合し、独立した条件式でも全違反を検査する。

| 原本 | 更新範囲 | 判別例 |
|---|---|---|
| 設定 5、6、3 | 上限 −1〜65 の67通り | 上限0では範囲・順序・合計の3違反。上限7では最小値と割当が逆でも受理されるので両方の値を確認 |
| 受注 8、3、2 | 引当済みと注文数が各 −1〜101 の10,609通り | 引当済みのゼロは有効、注文数のゼロは無効。同じ変更を別の原本に適用して省略項目を照合 |
| 勤務 480〜1020、休憩60分 | 終了 −1〜1441 の1,443通り | 終了480は順序と合計の両方に違反。開始1080だけでは拒否、終了1200も同時に変えれば単体は有効 |

別途、配送で日付の省略・明示 null・通常便への同時変更、プロパティ名が With と TryWith の型、原本の不変性と欠落を確認する。勤務終了を750にすると休憩の合計60分は収まるが、実際の休憩720〜780は枠外になる。`Factory.Validate` が休憩と勤務の両行に違反を返すことも確認する。

**現行の3アプリで置き換えられる更新は0か所。** [設定](../../../../examples/ConfigurationEditor/Model.cs) は入力から合計を計算し、[受注](../../../../examples/BusinessDataManagement/Ledger.cs) は旧引当を除いて数量を集計する。[工場](../../../../examples/FactorySimulator/Model.cs) も勤務ごとに休憩を集計し直す。3つとも確定した同じ型の原本から1項目を書き換える操作ではない。既存の規則・親の検証・行への対応付けは残る。

指定漏れと明示値の曖昧さは解消できた。一方、5型に追加した生成ソースは Linux・SDK 10.0.405 で計5,900バイト。全型対応の生成費、JIT・AOT、別の拡張メソッドとの競合は未評価。同名型、任意のメンバー名、参照型の null 許容性などへの一般化も試していない。2用途以上で繰り返しを減らせる実例がそろうまで、製品では現行の下書きとファクトリを使う。

## 再現

リポジトリのルートから .NET 10 SDK で実行する。既存の配布版とソース参照版を順に確認できる。StructuralView はアプリが使う開発版を両方で参照する。

GitHub Releases から [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0)、[Immutability 1.0.1](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.1)、[ValueCollections 1.1.0](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.0) の各 nupkg を取得し、空のディレクトリにまとめる。以下の `feed` にはその絶対パスを指定する。Roslyn などの依存パッケージは通常の NuGet ソースから復元する。

```sh
set -e
feed="$PWD/local-feed"
project=docs/experiments/validated-updates/Single
for version in 1.0.0 ""; do
    dotnet build "$project/Single.csproj" -c Release -m:1 \
        -p:RestoreAdditionalProjectSources="$feed" -p:EnableSourceControlManagerQueries=false \
        -p:VerifiedInvariantsVersion="$version"
    dotnet "$project/bin/Release/net10.0/Single.dll"
done
```

両方で12,119通りの照合と個別検査が成功すること。失敗は非ゼロ終了。生成コードは Single/obj/Release/net10.0/generated/Generator/Single.Changes に出力される。
