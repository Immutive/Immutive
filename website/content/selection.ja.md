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

先頭にどの点があるかを知るには、同じモデルから Reflection で別のスキーマを作り、キーの指定を上書きします。

{{code:corePosition}}

`occupant` は **Modified、A → B** です。`ByIndex(0)` は絞り込む前の列挙順で 0 番目の位置を追います。キー付きの一覧全体を比較すると[並べ替え](../comparison/#changes)が 1 件です。照合規則は一覧の定義時に決めます。整数のキーを渡しても位置照合には切り替わりません。[両方を手元で試す](../core/#start)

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

## 取得の成否と値の状態を区別する {#states}

[`StructureValue.Status`](../api/structurevalue/#member-status) で項目に到達できたかが分かります。読み取れた項目にセンサーのエラーが記録されていることもあります。

{{code:coreState}}

`old.Status` は **Present**、`recovered` は **true** です。センサーの `Error("OFFLINE")` が正常値の 0 に変わりました。[Core の例で実行](../core/#start)できます。

| 状況 | 判定方法 |
|---|---|
| 要素がない、または親が null | `Missing` または `NullAncestor`。`Value` を解釈する前に確認します。 |
| 項目に到達した | `Present`。null も含め、実際の値を確認します。 |
| 測定値、代替文字、未着、報告されたエラー | [`StructureReportValue<T>`](../api/structurereportvalue-1/) の `Value`、`Text`、`Unavailable`、`Error` を区別します。`Text("0")` と `Value(0)` は表示が同じでも差分になります。 |
| 取得関数が例外を投げた | 値が必要になった時点で評価が失敗します。入力や規則を直して評価し直します。同じ結果から再取得すると同じ失敗が返ることがあります。 |

`StructureTree` の階層は `Root.Children` からたどります。グループと単一値の両方を見るには[ノード](../api/structurenode/)を、末端の値だけなら `EnumerateScalars()` を列挙します。`Value` は単一値だけで読み取ります。空の一覧は子のないグループ、一覧自体が null ならその位置は null の単一値です。

## 項目を実行時に選び、入れ子の一覧をたどる {#lists}

画面で選択肢を作るには、入力を受け取る前に完全なスキーマの項目を列挙します。この例では 1 か所だけに存在する `X` を選びます。実際の画面では `GetDisplayName(uiCulture)` を表示し、ID を保持します。

{{code:corePicker}}

型付きの選択と同じく A の **10** が返ります。旧 ID が見つからなければ、以前の設定を残したまま選び直せるようにします。`GetSelection` に単一値の項目と、外側から繰り返しごとに 1 つの[要素指定](../api/structureelementselector/)を渡します。`GetAncestors(column)` を逆順にして `Repeated` だけを残すと、この順番になります。ユーザーの入力は事前に `KeyType` の型に変換します。型が違うとデータを読む前に `ArgumentException` が発生することがあります。複数の指定は一度に `Select` に渡します。選び直すときは完全なスキーマから始めます。

| コレクション | 指定方法 |
|---|---|
| 入れ子の一覧 | 外側のオブジェクトをキーで、その子の位置照合の一覧の 2 番目を `ByIndex(1)` で指定します。[入れ子の例]({{github}}/tests/StructuralView.ViewKeys/OrderFlow.cs) |
| 辞書・集合 | 辞書では `Key("A")` でキー、`ByKey("A")` で対応する値を選びます。集合では値そのもので要素を識別します。 |
| 矩形配列 | `Cells.ByCoordinate(0, 1)` でセル、`Shape` で各次元の下限と長さを取得します。[辞書と座標の例]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs) |
| フラグ | [`StructureFlags`](../api/structureflags/) で有効なビットを集合の要素として扱います。組み合わせ全体で比べたい場合は列挙型を単一値にします。 |

## 項目、要求、結果の識別方法を使い分ける {#identity}

| 識別方法 | 例 | 使い方 |
|---|---|---|
| `MemberId` | `Position` の中の `X` | 親の中で項目を指定。C# の名前を変える場合も `StructureSchemaMemberId` で ID を維持 |
| `SchemaId` と `Id` | この配置の X の定義 | [`TryGetField`](../api/structureschema-1/#member-trygetfield) で取得。移動後も追うなら保存前に `WithFieldId` で ID を固定 |
| `SelectionIndex` | [欠損の例](#missing)で A は 1 | 元の要求を特定。選択せずに読んだ場合は null |
| [`StructurePath`](../api/structurepath/) | `Items`、キー A、`Position`、`X` | `TryGetNode` で値を探す。辞書のキーと値が同じ経路を持つ場合は `IsMapKey` も確認 |

論理位置の比較には `path.Equals(other)` を使います。文字列の `[7]` はキーと位置のどちらもあり得ます。先祖からたどるには `StartsWith` で確認してから `RelativeTo` で相対経路を取得し、`Concat` で全経路に戻せます。単一値が null でもノードがあれば検索は `true`、要素がない場合やツリーの範囲外は `false` です。

<!-- next -->
`choice.Reference` は 2 つの ID を [`StructureFieldReference`](../api/structurefieldreference/) にまとめます。これを `TryGetField` に渡し、行の条件は別に保持します。
<!-- /next -->

## 選択を保存し、新しい入力で開く {#restore}

[項目選択の例](#lists)の続きです。経路による検索と、[選択の構成要素](../api/structureselectionparts/)から復元する方法を比べます。

{{code:corePath}}

どちらでも **15** が取得できます。設定を列に分けて保存するなら `ExportSelection` を使います。項目順、入れ子の指定順、照合規則、各キーの符号化方式・版・データを保持してください。1 つの JSON 文書にするなら [`SaveSelection` と `RestoreSelection`](../migration/#restore) を使います。どちらも値や関数は保存しません。[絞り込みの条件](../comparison/#matching)はアプリの設定から組み立て直します。

## 復元する前に単位を照合する {#contracts}

[タプルを使った例](../core/#start)の続きです。同じ `x` でも単位がミリメートルに変わりました。選択は復元できてしまう場合があるので、新旧の**定義**を先に比較します。

{{code:coreAudit}}

`mismatch.Kind` は `Modified` です。[項目の契約](../api/structurefieldcontract/)が `px` から `mm` に変わったことが分かります。単位の変換処理は行いません。格納する型ごとに異なる安定した ID を使い、計算式と比較器の版を管理します。ID を変えずに関数だけ変更すると検出できないため、[既知の入力での確認と復元失敗時の処理](../migration/#changes)も必要です。
