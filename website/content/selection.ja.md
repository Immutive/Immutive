# ID で点を選んで値を読む

点 A の X 座標はいくつでしょうか。[最初の入力](../concepts/#inputs)では A が (10, 1)、B が (20, 2) にあります。B が先頭に来ても、A の X 座標 **10** を取得できるようにします。

## 1 つの値を読み取る {#read}

前の章の[点のモデル](../concepts/#model)と変数 `before` を使います。[サンプルを実行](../guide/#app)して、`website/sample/Exercises.cs` を 1 行ずつ追うこともできます。

{{code:lookup}}

1. `Data.StructureFields` から、モデルの定義に基づいて生成された項目をたどれます。`Items` で ID が `"A"` の要素を選び、その中の `Position.X` を指定します。
2. `schema.Select(xA)` で 1 項目に絞ったスキーマを作ります。元の `schema` は別の選択にも使えます。
3. `selected.Read(before)` で入力を読み取ります。LINQ の `Single()` は、`Values` の結果がちょうど 1 件のときにその 1 件を返します。

`current` を確認すると、`Status` は `Present`、`Value` は整数の **10** です。

## 一覧を逆順にする {#keys}

B が先頭、A が 2 番目になる新しい入力を作ります。元の `before` の先頭は A のままです。

{{code:reversePoints}}

`moved.Value` は引き続き **10** です。[`ByKey("A")`](../api/generator/#ByKey) は `StructureSchemaKey` を付けた `Id` で要素をたどります。ID には同じ一覧の中で重複しない、null 以外の値を使います。`ByIndex(1)` は位置で照合する一覧でだけ使えます。

## すべての点の X 座標を読む {#scope}

`ByKey("A")` を `All()` に替えると、一覧のすべての要素をたどります。1 つの指定から 0 件以上の結果が返るようになります。

{{code:allPoints}}

今回の `coordinates` には **10** と **20** の 2 件が入ります。どちらも最初の 1 つの指定から得られたため、`SelectionIndex` はどちらも 0 です。

## 存在しない ID を指定する {#missing}

C、A の順に X 座標を要求します。入力にあるのは A と B だけです。

{{code:missing}}

| 要求した ID | `SelectionIndex` | `Status` | わかること |
|---|---|---|---|
| C | 0 | `Missing` | ID が C の要素はない |
| A | 1 | `Present` | X 座標は 10 |

C の `Path` は `Items` までしか示しません。要求した ID を順番に保持し、結果ごとの `SelectionIndex` で元の指定を特定します。`All()` で複数の値が返ると、結果の通し番号だけでは対応がずれます。

今回の `X` は `int` 型です。null を許す項目を持つモデルでは、値が null のときに `Status` を確認します。`Present` なら項目まで到達し、その値が null でした。`NullAncestor` なら途中の親が null だったため、その先に進めませんでした。

## ほかの一覧に応用する {#lists}

一覧が入れ子のときは、外側から順に、一覧ごとに要素を指定します。実行時に項目を選ぶなら、`GetFields` で項目を列挙し、`TryGetField` でスキーマ ID と項目 ID に合う項目を探します。`GetSelection` には一覧ごとに 1 つずつ要素の指定を渡します。`Where` で条件を指定することもできます。比較では片側でも条件に合えば両側が対象になります。

[サービス設定のルートを逆順にする](../playground/?reversed=1&tab=tree)と、別のモデルでも同じ仕組みを試せます。`pay` が 2 番目に移っても、変更 2 件は同じルートにあります。

[選択の API](../api/structureschema-1/) · [辞書と座標の実行例]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs)
