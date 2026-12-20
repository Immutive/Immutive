# 比較

1 つの時点の値を読むなら [`Read`](../selection/#read)、2 つの時点の要素を照合するなら `Compare` を使います。[変更の有無・件数・明細から操作を選ぶ](#reuse)

## 一覧全体を比較する {#compare}

[生成したスキーマ](../concepts/#model)は `Item.Id` で点を照合します。[変更前後の一覧](../concepts/#inputs)を渡します。

{{code:basicBoth}}

`diff.Changes` に `Position.X` の[変更が 2 件](../?file=compare#demo)あります。各変更の `Path` で要素と項目を特定できます。

| 操作 | A の X | B の X |
|---|---|---|
| `Read(before)` | 10 | 20 |
| `Read(after)` | 15 | 25 |
| `Compare(before, after)` | 10 → 15 | 20 → 25 |

すでに [`StructureComparison`](../api/structurecomparison/) があれば、`diff.Before` と `diff.After` のツリーで比較に使った値を確認できます。[絞り込みの条件によっては単独で読んだ場合と対象が変わります](#matching)。

## A の X 座標だけを比較する {#select}

一覧全体の比較を次のコードに置き換えます。`ByKey("A")` で要素を指定し、`Select` でその X 座標だけに比較対象を絞ります。

{{code:basicA}}

- [A のみ](../?scope=a&file=compare#demo)では **1 件**（10 → 15）。B は比較対象外です。
- [B のみで B を変更しない場合](../?scope=b&keepB=1&file=compare#demo)は **0 件**。一覧全体には A の変更が 1 件残ります。

2 件とも数えて A だけを表示するには、一覧全体を比較してから [`ForDisplay` で B の X の変更を隠します](../display/#visibility)。比較対象外の変更は表示時に戻せません。

## 変更の有無・件数・明細で操作を選ぶ {#reuse}

点 A と B が両方変わる例で、結果をどう使うかによって選びます。

| 目的 | 操作 | 停止条件 |
|---|---|---|
| 変更の有無だけ知る | [`diff.HasChanges`](../api/structurecomparison/#member-haschanges) → `true` | 最初の差分まで。変更なしなら最後まで。照合用のキーは先に読む場合がある |
| 1 回で全件を集計する | [`schema.VisitChanges`](../performance/#evaluation) → カウンターは **2** | 通知ごとに `true` で続行、`false` で停止。メソッドの戻り値は完了の有無 |
| 後で明細を開く | [`diff.Changes`](../api/structurecomparison/#member-changes) → A と B | 必要なところまで列挙。読み取った変更を再利用できる |

有無を確認してから詳細を開くなら、`HasChanges` を調べた後も**同じ `diff` を保持**します。`Read` や `Compare` を呼び直すと新しい評価になります。[表示](../display/#language)を終えるまで両側の入力を固定してください。

基準を共有するには、**同じスキーマインスタンス**で単独に読んだ 2 つのツリーを [`CompareTrees`](../api/structureschema-1/#member-comparetrees) に渡します。`Select` や `RestoreSelection` をやり直した別のインスタンスのツリーや、前の比較の `After` を渡すと `ArgumentException` が発生します。[絞り込みで対象が変わる例](#matching)

[入力の単位と型をそろえる例]({{github}}/tests/ChangeReuse/CommonOrder.cs) · [再利用と例外のテスト]({{github}}/tests/ChangeReuse/TreeReuse.cs)

## 変更の種類ごとに結果を読む {#changes}

前後のノードを参照する前に [`change.Kind`](../api/structurechange/#member-kind) を確認します。枝全体が 1 件の変更なら、[帳票で子を展開](../display/#tables)しても件数は変わりません。

| 種類 | 例 | 確認する値 |
|---|---|---|
| `Added` | C を追加 | `After` と、順序があれば `AfterIndex`。`Before` は null |
| `Removed` | B を削除 | `Before` と、順序があれば `BeforeIndex`。`After` は null |
| `Modified` | A.X を増加 | 両側のノード。単一値を読む前に種類を確認。グループの境界やコレクションの規則が変わる場合もある |
| `Reordered` | A と B を逆順に変更 | `BeforeOrder` は A、B、`AfterOrder` は B、A。両側のノードは null で `Path` は一覧の位置 |

並べ替えは両側に残るキーの相対順で判定します。先頭に C を挿入しただけなら A と B の相対順は変わりません。通常の辞書や集合は列挙順を無視し、`OrderedDictionary` では残ったキーの順も比較します。コレクション全体の変更では [`PolicyChanges`](../api/structurecollectionpolicychange/) で種類、キーの等価性、値の等価性、順序の規則の変化を区別できます。[コレクションのテスト]({{github}}/tests/ChangeReuse/CollectionSemantics.cs)

## 行を照合し、前後の値で絞り込む {#matching}

先に[キーと位置](../selection/#keys)のどちらで照合するかを決めます。既存のスキーマが位置照合の場合、最上位にある非再帰のオブジェクト一覧には、合成や選択の前に [`WithKey`](../api/structureschema-1/#member-withkey) でキーを追加できます。変更後のスキーマから一覧を取得し直してください。入れ子の一覧は定義時にキーを指定します。

次に **X が 15 未満**の点に絞ります。A は 10 から 15 に移動して条件から外れます。削除と判定されるでしょうか。

{{code:coreThreshold}}

`original.Values` は 10 の 1 件、`revised.Values` は空です。A 自体は残っています。比較では**片側でも条件を満たす**と両側が対象になるため、`diff.Changes` は 10 → 15 の `Modified` が 1 件で、`diff.After` にも 15 が残ります。[手元で実行する](../core/#start)

型付きの値で判定するなら `Where`、表示文字列を検索するなら `WhereDisplayValue` を使います。後者は言語や丸めで対象が変わります。どちらも関数を含むため、`SaveSelection` では `NotSupportedException` が発生します。検索条件は別途保存してください。

## 行の照合と値の等価性を分ける {#equality}

A の ID の表記だけを `a` に変え、座標と B は元のままにします。[生成したスキーマ](../concepts/#model)では、表記が変わると別のキーになります。行の照合で大文字と小文字を区別しない場合、さらに ID の文字列の比較でも区別しない場合を試します。

{{code:coreMatch}}

| スキーマ | 同じ行か | 結果 |
|---|---|---|
| `Data.StructureSchema` | 別の行 | A を削除し a を追加 |
| `relaxed` | 同じ行 | `Id` の `Modified` が 1 件 |
| `folded` | 同じ行 | `HasChanges` が false |

Reflection で直下の項目をキーにするなら `KeyMember`、計算したキーなら `KeyBy` を使います。[`WithComparer`](../api/structureschema-1/#member-withcomparer) は照合後の値の判定に使います。等価なキーには同じハッシュ値が必要です。大文字と小文字を区別しないと、**同じ一覧にある** A と a は重複になります。[設定の保存](../selection/#contracts)には安定した規則 ID を使います。

[状態を持つ値](../selection/#states)が独自の型なら [`WithVariant`](../api/structureschema-1/#member-withvariant) で元のオブジェクトを保持したまま通常の金額を抽出できます。`WithVariantComparer` と `WithVariantFormat` には通常値とそれ以外の規則を別々に指定します。価格未着を 0 と表示しても確定した 0 と区別できます。[独自の価格型を使った例]({{github}}/tests/TypedPricing/StatefulPrices.cs)
