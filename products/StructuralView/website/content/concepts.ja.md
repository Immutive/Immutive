# スキーマとデータ

**スキーマ**は項目の構造と要素の照合方法を定めます。点 A と B が動いても、ID で同じ点を追えます。[既存の型に属性を付けられない場合](#sources)も定義できます。

## 属性で起点とキーを指定する {#model}

[実行例](../guide/#run)の抜粋です。`Point` が座標を表し、`Item` がその位置 `Position` と識別用の `Id` をまとめます。`Data` はその一覧です。

{{code:basicModel}}

- `[GenerateStructureSchema("data")]` で `Data` を起点にします。`"data"` はスキーマの ID です。
- `[property: StructureSchemaKey]` で `Item.Id` を照合のキーにします。ID は一覧の中で一意にしてください。重複や `null` を検出すると `ArgumentException` が発生します。

## 構造ツリーを読む {#definition}

Core の[ソース生成器](../api/generator/)がビルド時に 2 つのプロパティを生成します。`Data.StructureSchema` はツリー全体の定義です。`Data.StructureFields` からは、個々の項目を型安全に選べます。

| 構成 | 例 | 意味 |
|---|---|---|
| スカラー | `Id`、`X`、`Y` | それぞれが 1 つの値を持つ |
| グループ | `Position` | `X` と `Y` を 1 つの点にまとめる |
| 繰り返し | `Items` | 同じ構造の `Item` を 0 個以上並べる |

[チュートリアルの構造ツリー](../#demo)で `Items` から `Position`、その下の `X` と `Y` をたどれます。項目の種類と階層はデータを用意する前に決まります。表の行や列は出力時に決めます。

`GetFields()` と `GetFields(parent)` で[項目の選択肢](../selection/#lists)を作れます。空の一覧でも繰り返しには要素の定義があります。再帰する型では[探索する深さを制限](#rules)します。

## 変更前と変更後の一覧を作る {#inputs}

ある時点のデータを固定したものを**スナップショット**と呼びます。最初の位置は A が (10, 1)、B が (20, 2) です。

{{code:basicBefore}}

`before` を残し、各点の X を 5 ずつ増やした新しい `Data` を作ります。同じスキーマで[前後の一覧を比較](../comparison/#compare)できます。

{{code:basicAfter}}

## 入力全体を固定する {#snapshots}

- 順番やキーも含め、**到達できるすべての値**を不変に保ちます。可変のデータは編集前後に別々にコピーします。同じ参照を 2 回渡すと読み取りが省略され、変更を見失うことがあります。
- 上の例では両方の点が動きます。[A だけ変更する例](../?file=inputs&keepB=1#demo)では B に `before.Items[1]` を再利用します。**変わらない子は共有**でき、枝ごとに別の位置を持ちます。再帰する型を使う場合も入力全体に循環がないようにします。
- 外部の値も固定し、取得関数、条件、比較器は同じ入力に同じ結果を返すようにします。並行して使う場合は関数も並行実行できるようにします。

## 属性の有無でスキーマの作り方を選ぶ {#sources}

| モデル | 定義方法 | 条件 |
|---|---|---|
| 起点に属性を付けられる | [ソース生成器](../api/generator/) | 項目名とキーの型をコンパイル時に検査。未対応の構造は診断が出る。Reflection への自動切替なし |
| 公開インスタンスのフィールドと読み取り可能なプロパティを使う（インデクサーを除く） | [`StructureSchema.From<T>`](../api/structureschema/#member-from) で Reflection | 属性なしで使え、既存の属性も反映。メタデータと動的コードが必要。トリミングや Native AOT の制約に注意 |
| 項目を明示するか条件で選ぶ | [`Define<T>`](../api/structureschema/#member-define) と[手書きの取得関数](../core/#start) | 公開する項目と安定した ID、表示名、キーを自分で決める |

**外部の型に属性を追加できない場合**は、`From` で公開項目を取り込み、選択の前に `Extend` で計算項目を追加できます。[属性のない Point](#model) は X と Y だけを持ちます。

{{code:coreExternal}}

[実行例](../core/#start)では `total.Value` は **11** です。3 番目の項目は `extended` だけにあります。どの方法でも [`StructureSchema<T>`](../api/structureschema-1/) ができます。同じ ID の別の定義があっても、項目は使うスキーマから取得します。

[ビルダー](../api/structurebuilder-1/)では単一値に `Scalar`、子のスキーマに `Group`、オブジェクトや単一値の一覧にそれぞれ `Repeat`、`RepeatValues` を使います。ルート自体が一覧なら [`Sequence` や `SequenceValues`](../api/structureschema/#member-sequence) を使えます。

## 何を変更 1 件と数えるか決める {#rules}

`Position` を展開すると、両方の座標が変わったときに X と Y の変更が各 1 件になります。点全体を単一値にすると、点の変更 1 件として扱えます。この場合、`X` だけを選ぶことはできません。

- **属性**では `StructureSchemaScalar` と `StructureSchemaStructure` で展開の有無を選びます。`StructureSchemaIgnore` で項目を除外できます。位置指定レコードの引数では `property:` を付けて公開プロパティを指定します。
- **Reflection** の `From<T>(id, configure)` では [`For<T>()`](../api/structurerules/#member-for) で宣言型ごとの既定を指定します。`Member` で直下のプロパティやフィールドを選び、さらに `Elements<TElement>()` で要素を指定できます。`AsScalar`、`AsStructure` と `Equality` で展開と等価性を別々に決めます。項目の規則は型の既定より優先されます。同じ場所の指定が矛盾すると定義時に失敗することがあります。
- **派生スキーマ**では `Without` で項目を除外し、`Transform` で特定のグループや繰り返しの規則を変更できます。[キーの照合と値の比較](../comparison/#equality)も区別します。変更を済ませてから `Select` します。

再帰するモデルでは、同じ型の子に `RepeatSelf`、相互参照には[宣言](../api/structuredeclaration-1/)と `GroupReference` や `RepeatReference` を使います。定義は `GetFields(parent)` で 1 段ずつ調べます。孫までなら `GetDescendants(parent, maxDepth: 2)` です。再帰する枝を上限なしで列挙すると `InvalidOperationException` が発生します。[再帰のテストを読む]({{github}}/tests/ExtensionScopes/Program.cs)

## 用途別のビューに計算項目を追加する {#compute}

ほかの利用先に元のスキーマを残したまま、特定のビューに計算を追加できます。例えばリクエスト枠の上限と使用数だけを保存し、ダッシュボードに残りの回数も表示します。

{{code:compute}}

元のスキーマは 2 項目のままです。`Extend` で `dashboard` に 3 番目の項目を追加しました。使用数が 60 から 85 に増え、選んだ残り回数が **40 から 15** に減ります。[サンプルプロジェクト]({{base}}sample.zip)の `Exercises.cs` で確認できます。

[点の一覧](#inputs)では各 `Item` に計算項目を追加し、A の分を選びます。[Core の例を実行](../core/#start)すると **11 → 16** と出ます。

{{code:coreMetrics}}

`sum` は追加項目の定義です。`ByKey("A").Get(sum)` で点 A を指定します。`"metrics"` は拡張の ID、`"x-plus-y/v1"` は[定義の照合](../selection/#contracts)に使う計算式の版です。

| 計算を適用する範囲 | 操作 |
|---|---|
| ルートだけ | `ExtendRoot`。同じ型が子孫にも現れる場合に指定 |
| 特定のグループや一覧 | [`Extend`](../api/structureschema-1/#member-extend) に対象を指定。繰り返しでは各要素、繰り返しの外のグループではルートを入力として受け取る |
| 同じ宣言型のすべての配置 | `ExtendAll`。元の定義の中で再帰する配置も対象 |
| 同じ子の定義を使う配置 | `ExtendShared` に共有している定義のインスタンスを渡す。ID の一致だけでは対象にならない |

複数の結果が同じ変換を使うなら、[計算用のモデル]({{github}}/tests/TypedPricing/Program.cs)を使って拡張し、[`StructureViewFields`](../api/structureviewfields-2/) から項目を取り出せます。入力全体をスキーマに合わせるなら [`MapSource`](../api/structureschema-1/#member-mapsource) で受け取ったデータを変換します。評価中は外部の価格表や設定も固定してください。
