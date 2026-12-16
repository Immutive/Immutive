# どの項目を比較するか

注文の変更を確認するときは、まず比較に含める項目を決めます。送料と明細 7 の単価・小計だけを確認する例で、定義から実際の値までをたどります。

## 注文のツリーから選ぶ

[注文の型](../tests/OrderExample/Order.cs) にあるのは、配送の設定と明細の一覧です。次の図は注文を一つも読み取らずに分かる構造です。

```text
注文 Order
├─ 配送 Shipping
│  └─ 送料 Cost
└─ 明細 Lines  （Id で照合する繰り返し）
   └─ 要素 Line  （グループ）
      ├─ Id
      ├─ 単価 UnitPrice
      ├─ 数量 Quantity
      └─ 小計 Subtotal  （単価 × 数量）
```

`Order.StructureSchema` には、このツリーの読み方と比較方法が定義されています。`Order.StructureFields` はツリーの項目を名前で指定するための入口です。たとえば `Order.StructureFields.Lines.UnitPrice` は、[条件を指定する](display.md#表示文字列で明細を探す)ときに使う明細共通の単価です。読み取るときは `Order.StructureFields.Lines.ByKey(7).UnitPrice` のように、対象の明細も指定します。

```csharp
var schema = Order.StructureSchema;
var fields = Order.StructureFields;
var line = fields.Lines.ByKey(7);
var selected = schema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);
```

`Select` は項目と範囲の組み合わせを検査し、選んだ範囲を読む `StructureSchema<Order>` を返します。ここまで注文の値は読みません。注文を渡すと、明細の照合に必要な各明細のキーを調べます。明細 8 の単価は読みません。

| 調べる範囲 | 明細の指定 | 明細の順番が変わったとき |
|---|---|---|
| 明細 7 | `ByKey(7)` | 同じキーの明細を追う |
| 全明細 | `All()` | 一覧の照合規則に従う |
| 先頭の要素 | `ByIndex(0)` | 位置で照合する一覧の先頭を読む。キー付きの注文例では使えない |
| 条件に合う明細 | [元の値や表示文字列で絞り込む](display.md#表示文字列で明細を探す) | 比較では片側でも合えば両側を調べる |

> 明細に `Source` や `Where` など一覧の操作と同名の項目がある場合も、範囲を指定した後なら `lines.ByKey(7).Source` のように選べます。条件に使う項目の定義は、たとえば文字列なら `lines.Source.Element.GetField<string>("Source")` で取得できます。

## 結果を取り出す

一つの注文には `Read`、二つの注文には `Compare` を使います。どちらも同じ型のツリーから値を取得できます。

```csharp
StructureTree tree = selected.Read(after);
```

| 目的 | 呼び出し | この例の結果 |
|---|---|---|
| 注文を一つだけ読む | `tree.Values` | 選択順に 1500.5、50、100 |
| 選んだ項目のツリーを開く | `tree.Root` | 配送と明細の下に選択した値 |
| 変更を確認する | `var comparison = selected.Compare(before, after);` | `comparison.Changes` に単価と送料の 2 件 |
| 比較に使った変更後の注文を表示する | `comparison.After.Values` | 変更後の値を取得し直さずに使える |

`Read` と `Compare` は呼ぶたびに新しい評価を始めます。一つの結果からは、値の一覧、ツリー、[複数の言語での表示](display.md) を繰り返し使えます。

指定したキーの明細がなければ `Missing`、途中の親が null なら `NullAncestor` です。項目そのものが null の場合は `Present` で、値が null です。空の一覧を `All()` で読むと値は 0 件です。

## 単価の再取得を避ける

変更前後の注文がそろっていれば、最初に `var comparison = selected.Compare(before, after);` として、その結果を画面で共有します。[取得回数を確認する例](../tests/ChangeReuse/TreeReuse.cs) では、明細が 1 件の注文を次の順に開きます。条件を付けずに明細を比較したときの累計です。

| 画面で開くもの | 変更前の単価の取得回数 | 変更後の単価の取得回数 |
|---|---:|---:|
| 比較を準備 | 0 | 0 |
| `comparison.Before.Values` を列挙 | 1 | 0 |
| `comparison.Changes` を列挙 | 1 | 1 |
| `comparison.After.Values` を列挙 | 1 | 1 |

先に `Read(before)` で単価を表示してから `Compare(before, after)` を使うと、変更前の単価をもう一度取得します。最初の注文だけが届いた時点で作ったツリーを後から比較に渡す操作は、現在の公開 API にはありません。

単価が 100 以上の明細を `Where` で選ぶ場合、変更前が 100、変更後が 50 なら、変更後の注文を単独で読んだ結果は空です。比較では片側が条件を満たせば両側の値を使うため、`comparison.After.Values` から 50 を取得でき、変更は 100 から 50 への値下げになります。片側だけを表示する場合でも、条件の判定に両方の入力を読むことがあります。

一つのツリーを繰り返し検索する場合、`Values` の列挙は目的の項目に達するまでに別の値も読みます。対象の明細があらかじめ分かっているなら、先に `ByKey` で選んでおきます。多数の値を何度も探す場合は、同じ結果の中で取得できた値だけを `Path` で索引化できます。欠損は同じ親の位置を指すため、[元の指定の位置](keys.md#取得件数が変わる指定を画面の行に戻す)で区別します。別の定義とパスが一致しても、取得関数が同じ意味を持つとは限りません。

取得関数が例外を送出した場合も、同じ結果でその項目をたどると失敗が再現します。入力を修正して再試行するときは、新しい評価を始めます。

## 変更を一度だけ処理する

変更の有無を知るだけなら `comparison.HasChanges` で最初の変更まで調べます。多数の変更を集計する場合は、個々の変更を受け取り、その場で数えることもできます。

```csharp
var counter = new ChangeCounter();
selected.VisitChanges(before, after, ref counter);
```

```csharp
internal struct ChangeCounter : IStructureChangeVisitor
{
    public int Count { get; private set; }

    public bool Modified<TValue>(in StructureVisitPath path, TValue before, TValue after)
    {
        Count++;
        return true;
    }

    public bool Structural(StructureChange change)
    {
        Count++;
        return true;
    }
}
```

`Modified` は値の変更、`Structural` は追加・削除や並べ替えなどを受け取ります。続けるときは true、途中で止めるときは false を返します。この例では `counter.Count` は 2 です。

[注文例の全コード](../examples/OrderReview/Program.cs)　｜　[明細 512 件で件数の取得と詳細の再利用を比較](../benchmarks/README.md)
