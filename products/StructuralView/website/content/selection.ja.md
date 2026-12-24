# ID で点を選んで値を読む

点 A は (10, 1)、点 B は (20, 2) にあります。[キーで A を追う](#keys)と、B が先頭に来ても A の X 座標 **10** を取得できます。

## 1 つの値を読み取る {#read}

[生成した項目](../concepts/#model)と[最初の入力](../concepts/#inputs)を使います。`Items` で A を選び、その中の `Position.X` を指定します。

{{code:lookup}}

**`current.Value` は 10**、`current.Status` は `Present` です。`Select` で再利用できる定義を作り、`Read` で 1 つの入力を読み取ります。LINQ の `Single()` は結果がちょうど 1 件の場合に使います。[Exercises.cs を実行する](../guide/#app)

## 並べ替えた後もキーで追うか、位置で追うか {#keys}

各点の座標を変えずに A、B を B、A の順にします。照合方法は一覧の定義時に選びます。

| 追う対象 | 指定 | 並べ替えの前後 |
|---|---|---|
| 同じ点 | [`ByKey("A")`](../api/generator/#ByKey) | A → A、X は **10** のまま |
| 先頭の位置 | `ByIndex(0)` | A → B、X は **10 → 20** |

[キー付きの一覧](#read)では `StructureSchemaKey` を付けた `Id` で照合します。同じ一覧の中で重複しない、null 以外のキーが必要です。整数のキーでも位置照合には切り替わりません。

{{code:reversePoints}}

`moved.Value` は **10** です。キー付きの一覧全体を比較すると [`Reordered`](../comparison/#changes) が 1 件です。

`ByIndex` は位置照合の一覧で使います。絞り込み前の順で 0 から数えます。[実行例](../core/#start)で先頭の ID の変更 **A → B**（`Modified`）を確認できます。

<details><summary>Reflection でキーの指定を位置照合に切り替えるコード</summary>
{{code:corePosition}}
</details>

## すべての点の X 座標を読む {#scope}

`ByKey("A")` を `All()` に替えると、一覧のすべての要素をたどります。1 つの指定から 0 件以上の結果が返るようになります。

{{code:allPoints}}

今回の `coordinates` には **10** と **20** の 2 件が入ります。どちらも最初の 1 つの指定から得られたため、`SelectionIndex` はどちらも 0 です。

## 存在しない ID を指定する {#missing}

C、A の順に X 座標を要求します。入力にあるのは A と B だけです。

{{code:missing}}

| ID | `SelectionIndex` | `Status` | 結果 |
|---|---|---|---|
| C | 0 | `Missing` | `Path` は `Items` まで |
| A | 1 | `Present` | X 座標は 10 |

`All()` では 1 つの要求から複数の値が返る場合があります。ID を要求順に保持し、`SelectionIndex` で元の指定を特定します。

## null、欠損、取得失敗を区別する {#states}

`Value` を解釈する前に [`StructureValue.Status`](../api/structurevalue/#member-status) を確認します。

| 状況 | 結果 | 対処 |
|---|---|---|
| 指定したキーの要素がない | `Missing` | 要求した ID を確認 |
| 途中の親が null | `NullAncestor` | 親の値を確認 |
| 項目自体が null | `Present` | 到達した値を null として処理 |
| ジョブサービスがエラーを報告 | `Present` | 項目に記録されたエラーを確認 |
| 取得関数が例外を投げた | 評価時に例外 | 入力や規則を直して再評価。同じ結果を使うと同じ失敗が返る場合がある |

[実行例](../core/#start)ではジョブサービスの `Error("OFFLINE")` が正常値の 0 に変わります。`old.Status` は **Present**、`recovered` は **true** です。

<details><summary>ジョブサービスが報告した状態を確認する C# コード</summary>
{{code:coreState}}
</details>

[`StructureReportValue<T>`](../api/structurereportvalue-1/) で通常の値 `Value`、代替文字 `Text`、未着 `Unavailable`、エラー `Error` を区別します。`Text("0")` と `Value(0)` は表示が同じでも差分になります。

[グループと単一値](../api/structurenode/)は `Root.Children` から、末端の値だけなら `EnumerateScalars()` でたどります。`Value` は単一値だけで読みます。空の一覧は子のないグループ、一覧自体が null なら null の単一値です。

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
