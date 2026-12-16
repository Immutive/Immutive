# StructuralView の概念設計

**論理スキーマはツリーです。行・列・テーブルは表を出力するときに決めます。** 同じ注文から階層表示と明細表を作っても、明細の識別方法や、どの値が変わったかは共通です。

この文書には、この版で採用している設計とその理由を記します。使い方は[注文の実行例](../examples/OrderReview/Program.cs)、変更時の確認方法は[検証手順](verification.md)からたどれます。

## 定義と結果の関係

```text
StructureSchema<T>                         入力から独立した定義
├─ Read(input) → StructureTree             一つの入力の値
│  └─ ForDisplay(style) → StructureDisplayTree
├─ Compare(before, after) ───────────────┐ 入力を二つ渡す
└─ CompareTrees(left, right) ───────────┴→ StructureComparison
   ├─ Before / After → StructureTree       比較に使った左右の値
   ├─ Changes → StructureChange の列挙     論理位置ごとの変更
   └─ ForDisplay(style) → StructureDisplayComparison
```

### 入力を読む前に決まること

`StructureSchema<T>` は項目の構造、値の取得方法、要素の照合方法、値の等価性を定める不変の定義です。モデルからのソース生成、手書きの `StructureSchema.Define<T>`、Reflection を明示的に使う `StructureSchema.From<T>` のいずれでも、同じ定義と入力から同じ結果を得られるようにします。

| 定義の種類（`StructureFieldKind`） | 子の持ち方 | 注文の例 |
|---|---|---|
| `Scalar` 単一値 | 子を持たず、一つの値を返す | 単価、計算した小計 |
| `Group` グループ | 名前の付いた子を持つ | 配送設定の中に送料がある |
| `Repeated` 繰り返し | 要素の定義を一つ持つ | 明細ごとに同じ定義を使う |

要素自体が単一値の場合も、グループや繰り返しを含む部分ツリーの場合もあります。たとえば[出荷ごとの梱包数量](views.md#繰り返しの中をたどる)では、外側の繰り返しは出荷 ID、内側の数量は位置で照合します。出荷が 0 件でも、`GetFields(parent)` で要素の定義をたどれます。再帰する枝の子孫を一括で取得するときは `GetDescendants` に深さの上限を指定します。

[注文の例](selection.md#注文のツリーから選ぶ)では、`Order.StructureFields.Lines.UnitPrice` は明細に共通の単価の定義を指します。`Order.StructureFields.Lines.ByKey(7).UnitPrice` は明細 7 の単価を選ぶ指定です。どちらもこの時点では金額を取得しません。

### 入力を読むと決まること

`StructureTree` のルートから `StructureNode.Children` をたどると、実際の要素に到達します。結果の種類（`StructureNodeKind`）は `Group` と `Scalar` の二つです。

たとえば明細一覧があれば、一覧は各要素を子に持つ `Group` になります。空の一覧は子が 0 件の `Group`、一覧自体が null ならその位置は値が null の `Scalar` です。要素が単一値なら、その位置で直接値を比較します。グループなら、さらに子をたどります。

| 何を指すか | 使うもの | 例 |
|---|---|---|
| 定義上の項目 | 親の中での `MemberId`、定義上の配置を識別する `SchemaId` と `Id` の組 | すべての明細に共通の単価の定義 |
| 入力の中の位置 | `StructurePath` のメンバー ID、キー、インデックス | 明細 7 の単価 |
| 値を要求した指定 | `StructureValue.SelectionIndex` | `Select` に渡した何番目の指定か。0 始まりで、全体取得では null |
| 画面上の表記 | `StructureDisplayNode.DisplayPath` | 日本語で「明細・7・単価」。元の位置は `GetSourcePath()` で取得 |

一つの指定から複数の値が返る場合も、値が一つも返らない場合もあります。明細 7 と 8 を個別に指定して両方が欠けると、二つの結果の位置はどちらも親の明細一覧までになります。元の指定は `SelectionIndex` で識別します。表示名やパスの文字列表現は、保存する項目の識別子には使いません。

`tree.TryGetNode(path, out node)` は、このツリーにあるノードをルートから探します。位置照合では選択前のインデックス、キー照合では比較と同じ規則を使います。たとえば大文字と小文字を区別しない場合、変更前のキー「a」で変更後の「A」に到達でき、見つかったノードの位置には実際の表記「A」が残ります。欠損した値のパスを検索すると、到達できた親が見つかる場合があります。[位置とキーのテスト](../tests/ChangeReuse/Program.cs)

## 定義を作り、対象を選び、表示を決める

| 目的 | 操作 | 変わる範囲 |
|---|---|---|
| 見積書向けに小計を除き、税額を加える | `Without`、`Extend`、`Transform` | 派生したスキーマの定義。元のスキーマはそのまま使える |
| 最上位の明細一覧を位置による照合から ID による照合に変える | `WithKey` | 繰り返しの照合規則。個別の値の等価性は `WithComparer` で指定する |
| 明細 7 の単価だけを比較する | `Select` | 取得・比較の対象。元の定義は引き続き探索できる |
| 購入者の画面で送料を隠す | `StructureItemStyle.Hidden` または `StructureStyle.HiddenPaths` | 表示する範囲。元の値と変更は残る |

**定義の合成を済ませてから、最後に `Select` します。** 明細 7 の単価と明細 8 の小計を選んだ後で税額を足すと、どの明細の税額を読むかが決まりません。先に税額を定義すれば、他の項目と同じ方法で対象を明示できます。[見積書のテスト](../tests/DisplayContracts/Quote.cs)では三つの定義方法で、同じ選択を復元し、同じ差分を確認します。

### 追加の宣言と配置

計算モデルを合成する場合も、論理ツリーに単一値やグループが加わります。ルートや繰り返しに `Extend` するときは追加する定義と入力変換を一緒に指定できます。同じ計算モデルでも入力変換が違えば別の追加です。変換は選択した項目が必要になったときに実行し、一つの評価内で同じ対象の項目が共有します。[明細への合成と保存復元](extensions.md)

一括で単一値を追加するときは `ExtendAll` が元の宣言型、`ExtendShared` が共有する定義の実体を使います。一つの追加の契約と、選択で指定する個々の配置を区別します。自己参照先に伝えず親だけを派生させる場合は `ExtendRoot` を使います。除外した ID は同じ宣言で再利用できません。[定義の共有と再帰](../tests/ExtensionScopes/Program.cs)・[配置の契約](../tests/ExtensionScopes/Metadata.cs)

### 選択と逆引き

静的な選択式と、画面で選ぶ `GetSelection` は同じ `Select` に渡せます。画面上の名前には翻訳や重複があるため、選択に由来する変更や表示項目を `TryGetField` で定義に戻すときは選択元を検査します。別の定義に同じ経路があっても代用しません。[変更と表示からの逆引き](selection.md#変更や表示行から項目の定義を調べる)

辞書のキーと値には同じ論理位置があります。`AllKeys()` でキーだけを選べば商品の値を読む必要はありません。両方の指定を含む結果は `Values` の `IsMapKey` と `SelectionIndex` で区別します。矩形配列の座標は各次元の実際の添字で指定します。[辞書と配列の検証](../tests/StructuralView.ViewKeys/MapAndCoordinate.cs)

## 要素の照合と値の比較

先に要素の対応を決め、対応する位置で値を比べます。片側にしかない要素は `Added` または `Removed`、対応する値が異なる場合は `Modified` として報告します。単価の等価性を変えても、同じ明細を追うためのキーの照合規則は変わりません。

- 位置で照合する一覧では `ByIndex(0)` が元の先頭を指します。キー付きの一覧では `ByKey(7)` が並べ替え後も同じ明細を指します。比較対象のうち、両側に残ったキーの相対順が変わると、一覧に `Reordered` が生じます。
- 辞書はキー、集合は要素の等価性で対応を決めます。列挙順だけが変わっても差分は生じません。[照合規則と対応範囲](keys.md)
- `Where` で単価 100 以上を選び、単価が 100 から 50 に変わった場合、変更後だけを読むと対象外です。比較では片側が条件を満たすため、両側を対応付けて `Modified` を返します。値下げで条件から外れたことと、明細自体の削除を区別できます。
- 指定した要素が存在しなければ `Missing`、途中の親が null なら `NullAncestor`、項目に到達して値が null なら `Present` です。空の繰り返しに対する `All()` は 0 件です。

### 値の状態と取得の成否

[価格が回復した商品を探す例](price-recovery.md)では、取得した一つの単一値に `StructureReportValue<T>` を使います。通常値、代替文字、取得不可、入力で通知されたエラーは、それぞれ別の値です。いずれも項目まで到達していれば `StructureValueStatus.Present` です。取得関数が投げた例外をこのエラー値に変換することはありません。[状態の比較と表示](../tests/StructuralView.MetadataAcceptance/Program.cs)・[価格の検索と回復の判定](../tests/TypedPricing/PriceRecovery.cs)

## 評価と再利用

定義の構築や探索では入力を読みません。評価では、選択した値に加えて、照合に必要なキーや条件判定に使う値も読みます。必要な値を後から読むため、結果を使い終えるまで入力を変更しないでください。

一回の `Read` または `Compare` の結果の中で、取得済みの値や失敗を共有します。差分と左右の詳細を表示するなら、同じ比較の `Changes`、`Before`、`After` を使います。別に `Read` を呼ぶと新しい評価が始まります。[取得回数と失敗の再利用](../tests/ChangeReuse/TreeReuse.cs)

先に読んだ注文を後から改訂版と比べるときは、[同じスキーマインスタンスで読んだ二つのツリーを `CompareTrees` に渡します](selection.md#先に読んだ注文と比較する)。スキーマ ID や位置が等しくても、取得関数や照合規則が等しいとは限りません。同じ項目を改めて選んだスキーマも、別の取得元として扱います。

比較で共有するのは各入力の値や条件判定です。どの要素を比較に含めるかは、相手に応じて決めます。単独で読んだツリーの内容は変わりません。比較結果の `Before` と `After` はすでに相手の条件判定を反映しているため、次の比較には元の `Read` の結果を使います。[異なる相手との並行比較](../tests/ChangeReuse/ReuseBoundaries.cs)

繰り返しに追加した計算モデルの直下の単一値だけを全要素で比較する場合、計算結果を要素ごとに共有できます。毎回すべての中間ノードを作る費用を抑え、詳細を開いたときは同じ計算結果から元の論理位置をたどります。左右でキーの表記や要素の順序が違っても、変更前後の実際の位置を保持します。[追加した計算の比較と再利用](../tests/TypedPricing/ViewComparisons.cs)・[単価を共有する費用](../benchmarks/price-sharing.md)

一回だけ集計する場合は `VisitValues` と `VisitChanges` を使えます。受け手が `false` を返すと、そこで通知と走査を止めます。照合に使うキーや条件判定に必要な値は、その時点ですでに取得している場合があります。配列の走査を高速化するときも、要素の定義、論理位置、通知順と停止の扱いを保ちます。[走査のテスト](../tests/SelectionContracts/ArrayVisits.cs)

## 表示と出力

`ForDisplay(style)` は `StructureStyle` で指定した表示名、書式、表示順、非表示の設定を適用します。比較の左右は `GetCounterpart` で対応をたどれます。[表示言語や数値書式](display.md#表示言語と数値書式)を切り替えても、元の `Changes` は変わりません。[見積書の例](display-defaults.md)では翻訳の不足を入力データを読む前に確認できます。表示文字列を明示的に選択条件に使う `WhereDisplayValue` は、取得・比較の対象を決める操作です。

一つの比較から[階層表示や縦持ち・横持ちの表](../examples/OrderReview/tables.md)を出せます。`StructureLayout` は出力時の配置を指定します。非表示にした値や識別キーは元の結果に残り得るため、アクセス制御はアプリが行います。

左右の表示規則は別々に指定できます。変更の可視性は一つの変更につき一つです。枝の追加が複数の子として表示されても、元の変更は一件です。[変更の追跡](display.md#変更を一件ずつ調べる)では左右の対応と非表示の範囲を、[比較表の配置と展開](rendering.md)では出力する深さを扱います。[表示キー](collection-display.md)や表示上の深さで比較位置を決め直すことはありません。

[画面の内容を再利用して出力](rendering.md#画面に表示した内容を再利用する)するときは、`ForDisplay` で確定した項目名、表示キー、値の表記、翻訳をそのまま使います。出力時に変更できるのは配置です。同じ画面を複数の媒体に出しても翻訳や書式の関数を呼び直しません。元のツリーや比較に別のスタイルを適用すれば、表示対象と書式を改めて選べます。[再出力と並行実行の検証](../tests/RenderContracts/ComparisonLayout.cs)・[辞書を片側だけ展開する検証](../tests/RenderContracts/DictionaryTables.cs)

## 計算と保存をアプリとどう分担するか

計算結果も `Scalar` で定義します。計算方法、丸め、利用者が入力した数式やスクリプトの解釈・保存・実行はアプリが担当します。複数の計算で同じ価格表を引く場合は、[入力の変換と遅延評価の例](views.md#単価を一度だけ取得して金額と税額に使う)のように共有する値を明示します。別々の取得関数の内部にある共通処理は自動で推定しません。

| 保存したいこと | 操作 | 確認できること |
|---|---|---|
| 前回の定義と何が変わったか | `ExportStructure` と `StructureDefinitionSnapshot.Compare` | 項目の配置、宣言した型や規則の ID の違い |
| 前回と同じ項目を選べるか | `SaveSelection` と `RestoreSelection` | 保存した指定を現在の定義と照合規則で解決できるか |

選択を復元できても、型や計算の意味が変わっていることがあります。アプリが実行可能な定義を組み立て、必要な互換性を確認してから選択を復元します。関数の意味を変えたら規則 ID も更新します。同じ ID のまま税率だけを変えると、定義比較では検出できません。[再起動と移行の例](restart.md)・[再帰する部品の計算を再登録する例](../tests/ExtensionScopes/Reopen.cs)

## 設計を確かめる

| 確かめたいこと | 実行できる例とテスト |
|---|---|
| 出荷をキーで選び、梱包数量を位置で選ぶ。並べ替えや表の配置で変更箇所がずれない | [CheckLogicalTree](../tests/SelectionContracts/Program.cs) |
| 指定した要素の欠損、条件から外れた値、規則変更を区別する | [CheckStates、CheckPredicate、CheckRuleMigration](../tests/SelectionContracts/Program.cs) |
| 同じ親までしかたどれない複数の欠損を元の指定に対応付ける | [CheckOrigins](../tests/SelectionContracts/SelectionScreen.cs) |
| 送料を隠しても、変更は単価と送料の 2 件のまま | [注文の表示例](../examples/OrderReview/Program.cs) |
| 並べ替えや非表示の後でも、比較で決まった左右の対応をたどれる | [表示のテスト](../tests/DisplayContracts/DisplayTree.cs) |

リポジトリのルートから、入れ子の選択と見積書の比較を実行できます。

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
dotnet run --project tests/DisplayContracts -c Release -f net10.0
```

[小さな入力を全列挙する検査](combination-tests.md)も実行します。それぞれのテストの最後に、成功時は次のメッセージが表示されます。

```text
項目の選択・取得・比較を確認しました。
表示属性の照合に成功しました。生成・Reflection・実行時定義、3 通りの言語と書式
```
