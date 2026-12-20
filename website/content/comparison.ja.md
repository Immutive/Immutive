# 比較

`Compare` は 2 つのスナップショットを照合し、どの項目がどう変わったかを返します。どこまで比較するかは、呼び出しに使うスキーマで決まります。

## 一覧全体を比較する {#compare}

[最初の入力](../concepts/#inputs)を使います。変更後の X 座標は A が 15、B が 25 です。`Data.StructureSchema` は `Item.Id` をキーにして、A 同士、B 同士を照合します。

{{code:basicBoth}}

戻り値の [`StructureComparison`](../api/structurecomparison/) は、変更前のツリー `diff.Before`、変更後のツリー `diff.After`、変更の一覧 `diff.Changes` を持ちます。変更の有無だけを知りたい場合は `diff.HasChanges` を使います。

[一覧全体の比較結果](../?file=compare#demo)には、`Position.X` の変更が 2 件あります。各変更の `Path` から対象の ID と項目を、`Before` と `After` から変更前後の値を確認できます。

| ID | 変更前の Position.X | 変更後の Position.X |
|---|---:|---:|
| A | 10 | 15 |
| B | 20 | 25 |

## A の X 座標だけを比較する {#select}

一覧全体を比較したコードを次のコードに置き換えます。`ByKey("A")` で ID が A の要素を指定し、`Select` でその `Position.X` に絞ったスキーマを作ります。

{{code:basicA}}

[「A のみ」で試す](../?scope=a&file=compare#demo)と、変更は **A の 10 → 15 の 1 件** です。B の値も変わっていますが、この比較の対象から外れます。

次に「B のみ」を選び、「B は変更しない」にチェックを入れてください。選択範囲では変更が 0 件でも、一覧全体では A の変更が 1 件残ります。全件を確認するには、選択前のスキーマで比較します。

両方を変更件数に残す場合は、[表示時にだけ A を隠します](../display/#visibility)。`Select` で外した項目を `ForDisplay` で戻すことはできません。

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

## 結果をどこまで再利用するか決める {#reuse}

`Read` と `Compare` は呼ぶたびに新しい評価を始めます。結果を使い終えるまで両側の入力を書き換えないでください。同じ比較結果を複数の[表示](../display/)で使えます。

比較の基準を共有するには、絞り込みの例のように、**同じスキーマインスタンス**の `Read` の結果同士を [`CompareTrees`](../api/structureschema-1/#member-comparetrees) に渡します。`Select` や `RestoreSelection` をやり直すと別のインスタンスになります。別のインスタンスのツリーや前の比較の `After` を渡すと `ArgumentException` が発生します。比較結果の片側にはすでに相手側の条件判定が反映されている場合があるためです。入力の形式が異なる場合は先に[単位と型をそろえます]({{github}}/tests/ChangeReuse/CommonOrder.cs)。

[評価とメモリの計測](../performance/) · [再利用と例外のテスト]({{github}}/tests/ChangeReuse/TreeReuse.cs)
