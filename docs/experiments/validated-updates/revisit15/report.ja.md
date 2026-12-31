# #15　上限や注文数だけを変えるときに何を守れるか

**変更できる欄が決まっているなら、既存の `TryCreate` を呼ぶ用途別の関数に原本と変更値だけを渡す。** 設定と受注の両方で、名前付き引数でも転記元を取り違えると有効な別の値ができた。限定した関数なら、呼出箇所で他の欄を転記したり、更新先として指定したりする余地がない。関数内での転記は一度必要なので、その対応を試験する。

[#213 の TryWith](../Single/README.ja.md) には、その一度の転記も生成器に任せられる利点がある。一方で同型の書き先を間違えると、両用途で別の更新が通った。新しい独立 API、全型への生成、既存アプリへの組み込みは見送る。以下は [#15](https://github.com/Immutive/Immutive/issues/15) の再評価で、製品の採用や公開を決定する変更は含まない。

## 判定条件と手順

基準は [cc902270](https://github.com/Immutive/Immutive/commit/cc9022704250f3f3d8a4c01ff6df9f8f68ad3e599f8396d8eb980102549a0db6)。[共通方針第27版](../../../../policy/development.md#ライブラリごとの採否) に沿い、変更を繰り返す開発者が、変更しない欄を誤って書き換えず、拒否された後も確定した原本から訂正できるかを比較した。行数の純減を採用条件にしていない。各更新は既存の全件検証を一度通し、全項目、全違反のコード・対象・順序・宣言範囲、拒否時の null と原本を維持する。専用生成には [#411](https://github.com/Immutive/Immutive/issues/411) に従い、通常の関数に残る誤用への効果と生成費に見合う実用箇所を求める。

[抽出処理](extract.py) は [Budget](../../../../examples/ConfigurationEditor/Model.cs)、[Allocation](../../../../examples/BusinessDataManagement/Model.cs)、[Dispatch](../../../../products/StructuralView/website/invariants/Program.cs) からモデルと規則を取り出す。Immutability の属性を除き、[Invariants 1.5.0 のソース](../../../../products/StructuralView/src/Immutive.Invariants/README.ja.md#入力途中で判定できる規則を調べる)で任意の `GeneratePartial` を有効にした。比較用の `TryWith` は [#213 の生成器](../Single/Generator/Changes.cs) をそのまま参照した。数値は架空で、更新順は実験用。既存アプリがこれらの更新を行った回数を表さない。

## 履歴と失敗からの訂正

[試験](Program.cs)では、上限や数量を一つだけ変える。成功したら次の原本を採用し、失敗したら原本を保持する。毎回同じ原本に4方式を適用し、期待する全項目または独立に指定した違反列と照合した。次回の原本には限定関数の結果を使用した。

| 原本 | 指定値の順 | 各操作後の確定値 | 例 |
|---|---|---|---|
| 最小5、上限6、割当3 | 上限 7→0→4→5→8 | 7→7→7→5→8 | 0 で範囲 1〜64、順序、合計の3違反。4 に直すと順序だけ残り、5 で解消 |
| 在庫8、引当済み3、数量2 | 数量 4→101→6→5→0→3 | 4→4→4→5→5→3 | 101 で範囲 1〜100 と在庫の2違反。6 で在庫だけ残り、5 で解消。0 も拒否 |

.NET 10.0.16 と 11.0.1 で各11操作×4方式が一致した。受理6、拒否5。以下の転記数は、各操作をその場に書いたときの未変更項目の明示指定数。ループや関数で同じ記述を使い回せるため、行数や実行回数には換算しない。

| 方式 | この2型での利用側の記述 | 誤りを防げる範囲 |
|---|---|---|
| 名前付き `TryCreate` | 変更値1個と未変更2個 | 宛先が明示される。右辺に別の int を書ける |
| `SetCapacity(b, n, ...)`、`SetQuantity(a, n, ...)` | 関数ごとに未変更2個を一度対応付け。利用時は原本と変更値 | その関数には変更先の選択肢がない。実装時の右辺は要検査 |
| `(Draft(b) with { Capacity = n }).Evaluate()` | 型ごとに原本3個を一度対応付け。利用時は原本と変更欄 | 現行の Partial で未指定と明示値を区別。初期転記と書き先は利用側が決める |
| `b.TryWith(new() { Capacity = n }, ...)` | 利用側の未変更欄の指定は定義時も0個 | その都度原本から同名の欄を転記する。書き先は利用側が決める |

### 正常に見えて値が違う例

- 設定で `Minimum: b.Allocated` と `Allocated: b.Minimum` を渡すと、上限7への変更で (3,7,5) を受理。正解は (5,7,3)。受注では `Reserved: a.Quantity` で (8,2,4) を受理。正解は (8,3,4)。後者は下書きの初期化に移しても通った。生成による同名転記、正しく配線した限定関数の両方で訂正できる。
- 上限を4に下げる操作は拒否すべきだが、試作の `Minimum = 4` は (4,6,3) を受理。注文数を4にするつもりで `Reserved = 4` と書けば (8,4,2) を受理した。欄の選択は業務上の権限でもある。限定関数はこの引数を公開しない。複数の関数を公開すればどれを選ぶかは依然として利用側に残る。
- 引当済みが3から6になった後、古い原本なら数量4が通り、最新なら拒否される。限定関数、下書き、TryWith のどれでも再現した。保存時の版照合や在庫確認は必要。
- `new Allocation.Partial { Quantity = 4 }` は OnHand と Reserved が未指定になり、確定値を返さない。原本から補った下書きと TryWith は明示した `Reserved = default` を0にする。TryWith の全省略では3を維持する。速達で日付を省略した Partial は入力待ち、原本への空の TryWith は日付を維持する。明示 null では両方式とも CanShip(Method,ShipDate) を返し、通常便に同時変更すれば日付を解除できた。限定関数と全項目指定の TryWith は null 原本を引数エラーで拒否した。

## 採否の境界

- **独立ライブラリ**　共通化できるのは原本の存在確認や確定後の差し替えなど。型別の読み取りと生成を利用者の関数に委ねる限り、上の誤った転記を同じ型で渡せる。既存のファクトリと用途を限定した関数を越える保証を確認できなかった。
- **専用生成**　原本からの同名転記を人の手から外す効果は確認できた。今回の3型に追加される TryWith の C# は両 TFM とも合計3,631 B。これは Partial も生成した構成での追加ソース量。DLL や応答の差には換算できない。[旧40型比較](https://github.com/Immutive/Immutive/issues/15#issuecomment-8133282710)では全型生成で再ビルド中央値が 2,873.5→4,400.4 ms、1型の 2,940.4 ms は生成なしと範囲が重なった。SDK と型が異なるので旧結果を今回の性能値には使わない。複数の実用途で確定済み原本が保持され、広いモデルの複数の変更操作で同じ転記ミスが残れば、まず既存 Partial に原本からの初期化を任意で生成する案と比較する。別の変更型を増やさず同名転記を保証できるか、診断・名前衝突・生成量・ビルド費・実アプリの応答を確認する。この初期化生成案は未実装。
- **既存アプリ**　[設定](../../../../examples/ConfigurationEditor/Model.cs) は入力の欠損と行合計を扱い、[受注](../../../../examples/BusinessDataManagement/Ledger.cs) は旧引当を除いた在庫と商品ごとの合計を使い、[工場](../../../../examples/FactorySimulator/Model.cs) は休憩を毎回集計する。この3経路で原本の単一項目更新にそのまま置き換えられる箇所は0。[#213](../Single/Checks.cs) の勤務終了750と休憩720〜780では勤務枠単体で通っても親が2行を拒否する。親の検査、行と違反の対応、外部状態の再取得を省かない。階層の扱いは [#253](https://github.com/Immutive/Immutive/issues/253)、経路の再利用は [#257](https://github.com/Immutive/Immutive/issues/257) に分ける。

## 再現手順

検証環境は Linux x64、Python 3.12.14、SDK 11.0.101、.NET 10 と 11 のランタイム。生成器に必要な NuGet パッケージは通常のフィードから復元する。[このディレクトリ](.) で実行する。

```sh
set -e
python3 extract.py
dotnet build Revisit.csproj -c Release --artifacts-path "$PWD/obj/out" \
  --disable-build-servers -m:1 -p:UseSharedCompilation=false \
  -p:NuGetAudit=false -p:EnableSourceControlManagerQueries=false
for v in 10 11; do
  dotnet "obj/out/bin/Revisit/release_net$v.0/Revisit.dll" > "obj/net$v.txt"
  diff -u "net$v.txt" "obj/net$v.txt"
  wc -c obj/out/obj/Revisit/release_net$v.0/generated/Generator/Single.Changes/*.cs
done
```

[.NET 10 の出力](net10.txt) と [.NET 11 の出力](net11.txt) の差は先頭の実行版のみ。異なるパッチ版なら1行目を除いて照合する。実アプリの画面・保存・外部連携、公開パッケージの互換性、性能の再計測は含まない。
