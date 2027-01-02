# Editing · 不変モデルを編集する

**原本を変えずに**入力途中の文字列を残し、[変更を取り消し](#history)、[保存を拒否された下書きで再試行](#commit)できます。自作の画面では 1 つの編集セッションを共有でき、コンソールでも使えます。訂正箇所が 1 つで値も決まっていれば C# の `with` 式でも十分です。

## UI を使わずに座標を 1 つ変える {#point}

モデルのプロジェクトで [`Immutive.StructuralView.Editing`](../guide/#packages) を参照します。[Core](../core/) と生成器、[Validation](../validation/)、さらに Validation の依存先の [Invariants](../invariants/) を使います。

<!-- next -->
[編集要件](https://github.com/Immutive/Immutive/issues/9)を確認し、[同じ版のソース](../guide/#packages)を使ってください。
<!-- /next -->

[`Data`](../concepts/#model) の `[GenerateStructureSchema("data")]` に [`GenerateStructureEdits`](../api/generatestructureeditsattribute/) を併記します。[入力](../concepts/#inputs) `before` には点 A (10, 1) と B (20, 2) が入っています。

{{code:basicEdit}}

**点 A の X は原本で 10、下書きで 15** です。X を 10 に戻すとスキーマの比較規則で原本と等しいため、変更が消えます。

| 目的 | 参照先・操作 |
|---|---|
| 原本を確認する | `edit.Original` は最後に受け入れたモデルです。 |
| 下書きを調べる | `edit.Fields` で型付きの値を取得します。項目の変更は `x.IsChanged`、全体の変更は `edit.HasChanges`、未変換の入力は [`HasInvalidInput`](#input) で確認します。 |
| 保存前に候補を作る | [`TryBuild`](#commit) は未変換の入力があると失敗します。構築できても、規則違反があれば保存できません。 |
| 確定済みのモデルを使う | [確定に成功](#commit)すると、保存関数が返したモデルが次の `edit.Original` になります。 |
| 変更を取り消す | [項目だけ戻す、直前の操作を取り消す、下書き全体を戻す](#history) |

<details><summary>名前空間、完全なスキーマ、対応するモデル</summary>
<p><code>Immutive.StructuralView</code> とモデルの名前空間を使います。部品との連携や検証結果の処理には <code>Immutive.StructuralView.Editing</code> を追加します。<code>Select</code> で絞ったスキーマは依存先が欠け得るため、<code>BeginEdit</code> では拒否されます。<a href="{{github}}/website/sample/Basic.cs">Basic.Edit の全体</a>。</p>
<p>入力全体を不変かつ非循環に保ちます。生成対象は単一値、必須グループ、対応する単一値かキー付き行の null でない <code>ImmutableArray&lt;T&gt;</code> と <code>IReadOnlyList&lt;T&gt;</code> です。公開コンストラクターを選ぶには <a href="../api/structureconstructorattribute/">StructureConstructor</a> を使います。非公開の状態を保つには原本を最初に受け取る public static メソッドに <a href="../api/structurefactoryattribute/">StructureFactory</a> を付け、引数名と型をメンバーに合わせます。<a href="{{github}}/examples/EditingDomain/Shipment.cs">両方の例</a>。</p>
</details>

[Playground で保存拒否を試す](../playground/?tab=edit) · [自作の入力部品をつなぐ](#permissions)

## 同じ値が二つあるときは位置で選ぶ {#values}

`[5, 5]` に対して `ByIndex(1).Set(6)` を呼ぶと、2 番目の値だけが変わります。下書きは **[5, 6]**、Undo で **[5, 5]**、Redo で再び **[5, 6]** です。原本はそのままです。

<details><summary>値の一覧の宣言と編集</summary>
<p>名前空間は <code>System.Collections.Immutable</code> を使います。</p>
{{code:listModel}}
{{code:listEdit}}
<p><code>ByIndex</code> には下書きの現在の格納順で 0 から数えた位置を渡します。取得済みの項目は移動後も同じ要素を指します。一覧の操作には <code>Add</code>、<code>RemoveAt</code>、<code>Move</code>、<code>RevertAll</code> を使います。削除や保存成功後は項目を取り直します。</p>
<p><code>Move(1, 0)</code> で同じ値を入れ替えると、下書きには元に戻せる移動が残り、位置で比較した差分は 0 件です。別のスナップショットでも同じ行を追うには固定キーを使います。一覧全体の規則は候補の構築後に評価します。表だけを置く場合は、アプリで閲覧権限に応じて <code>session.Problems</code> の概要を表示します。</p>
</details>

[サンプル一式]({{base}}sample.zip)を展開し、`dotnet run --project website/sample -- --lists` で[一覧の 2 例]({{github}}/website/sample/Lists.cs)を実行できます。

## 親が違う二つの点 A を区別する {#nested}

レイヤーを選び、次に点を選びます。背面の **back/A.X** は 20 から 25 になります。背面を先頭に移動しても、前面の **front/A.X** は 10 のままです。

<details><summary>親と子のキーで指定する</summary>
{{code:layers}}
{{code:nestedEdit}}
</details>

キーは同じ親の中で一意かつ固定の値にし、null は使えません。原本の行を削除しても、確定まではそのキーを再利用できません。

<details><summary>行内の変更と、行の追加・削除・移動を分ける</summary>
<p><a href="#point">Data のセッション</a>を新たに開き、<code>var rows = session.Fields.Items;</code> で一覧を取得します。</p>
{{code:editRows}}
<p><a href="../api/editing-editrows-3/">EditRows</a> の <code>PendingRows()</code> で項目の変更や未変換の入力がある行を、<code>Changes()</code> で追加・削除・移動と<a href="../api/editing-rowchange-1/">前後の位置</a>を調べます。例では位置 0 の A を削除し、位置 1 に C が入り、B の相対順は変わりません。<code>Revert("A")</code> で A を、<code>RevertAll()</code> で一覧全体を戻します。キー付き行の移動は <code>Move(key, newIndex)</code> です。</p>
</details>

## 入力不正と検証エラーを区別する {#input}

[予約の時刻](../validation/#rules)は開始が終了より前で、終了が 20 時を超えると警告が出ます。[サンプル]({{base}}sample.zip)を展開し、`dotnet run --project website/sample -- --editing` で [EditTour.cs]({{github}}/website/sample/EditTour.cs) を実行できます。

{{code:editModel}}

{{code:editInput}}

**変換に失敗します。** [`SetInput`](../api/editing-editfield-1/#member-setinput) は false を返し、`InvalidText` に `"-"` が残り、`Value` は **11** のままです。この入力を使う規則は保留されます。`Problems` が空でも `HasInvalidInput` が true なら構築も保存もできません。

手動検証の `ValidateWith` では、規則に必要な項目を `TryGetInputValue` で読みます。ここでは `available` が false なので出力値を使わず、この入力に依存する規則だけを保留します。例えば、数量を変換できない商品の合計は保留し、別の商品は判定できます。未編集なら元の値を返し、許可された null や 0 でも true です。変換できた値が業務規則に合うかは別に検証します。元の値から変わったかはスキーマの等価性に従う `IsChanged` で確認します。

画面を切り替える前に `edit.HasPendingChanges` を確認します。型付きの変更と未変換の入力の両方を含みます。元の状態まで取り消すと、やり直しが可能でも未保存の変更はありません。`IsSaving`、`ExternalUpdate`、ファイル読込などアプリの処理中状態は別に確認します。保存を拒否されても下書きは残ります。

{{code:editBuild}}

**構築に成功します。** `Set(18)` で未変換の文字列が消え、(18, 17) の `TryBuild` は true を返します。順序の違反は `Validation.Issues` に **1 件**、`Problems` に **2 項目分**出ます。[どちらの確定方法](#commit)でも保存は止まります。

## 一つの違反に関係する複数の行を示す {#targets}

上限 7 枠に対して、キュー 41 に 5 枠、キュー 9 に 3 枠を割り当てます。上限超過は **1 件**、修正できる欄は **3 か所** です。`Immutive.StructuralView.Editing` をインポートし、項目はスキーマ上の ID で指定します。この例ではプロパティ名と同じです。

{{code:targetModel}}

{{code:targetEdit}}

`problems` には上限、キュー 41 と 9 の割当欄の順に同じ `Total` の診断が入ります。上限を 8 に直すと 3 か所とも診断が消えます。数値を変換できない間は合計の検証を保留します。[EditTour.cs]({{github}}/website/sample/EditTour.cs) を `--editing` で実行すると両方を確認できます。

* 規則、メッセージの引数、集計に含める行キーはアプリで決めます。違反件数は [`Problems`](../api/editing-edittargets/#member-problems) を呼ぶ前に数えます。保存・取込時にも同じ規則で再検証します。
* [`Rows`](../api/editing-edittargets/#member-rows) は 1 個以上のキーを順にコピーします。関連項目を指定すると先頭に置き、各行の経路は読み出すときだけ組み立てます。表の経路には親のキーも含めます。経路が一つなら [`At`](../api/editing-edittargets/#member-at) を使えます。この例ではキューが空で上限が負の場合、上限欄だけを指定します。
* 削除した行のキーが別の行に再利用されることがあります。Undo・Redo を含め、編集のたびに `ValidateWith` で対象のキーを求め直します。全対象の[閲覧権限](#permissions)を確認し、どの表示先でも開示できる場合だけ本文に合計を含めます。

更新時は同じ版の生成器でモデルのプロジェクトを再ビルドします。以前の生成コードでは経路から編集項目を特定できません。特定できない経路が一つでもあれば、全体で本文を伏せた診断 1 件になります。権限上案内できるセルを特定できなければ移動を控えます。

### 上限だけを変更したか確かめる {#checkpoint}

[EditTour.cs]({{github}}/website/sample/EditTour.cs) では、キューへの割当は合計 **8 枠** です。割当だけを集計する表示なら、上限だけが変わったときに合計をそのまま使えます。

{{code:editCheckpoint}}

`onlyCapacity` は **true** です。上限の検査には新しい値を使います。続けてキュー 41 の割当も変えると、同じ[目印](../api/editing-editcheckpoint/)に対して [`GetSingleChangedFieldId`](../api/editing-editsession-2/#member-getsinglechangedfieldid) は `null` を返します。

再利用したい結果と一緒に[目印を取得](../api/editing-editsession-2/#member-capturecheckpoint)します。`null` なら通常どおり計算します。変更がないとき、複数回の変更、未変換の入力、一括操作、Undo・Redo、`Refresh()` の後などが該当します。表の項目 ID は全行に共通する列を示します。検証結果や外部条件は別に確認してください。

## 整数ミリ秒を秒で入力する {#units}

**1,500 ms を 1.5 s と表示し、2.25 s と入力すると下書きに 2,250 ms が入ります。** 原本は 1,500 ms のままです。表示する値と保存する値の型が違う場合は、[EditConversions](../api/editing-editconversions/) に順変換と逆変換を登録します。書式は表示のときだけ適用します。

{{code:unitModel}}

{{code:unitEdit}}

変換を共有するセッションは同じ Schema インスタンスから開始します。派生した Schema では、同じ項目 ID が別の列を指す可能性があります。変換をその Schema で登録し直してください。

[EditTour.cs]({{github}}/website/sample/EditTour.cs) を `--editing` で実行できます。列は代表する行の項目で指定し、同じスキーマの全行に適用します。保存後は新しい項目に結び直します。逆変換を省略すると読み取り専用です。

| 操作 | 結果 |
|---|---|
| 1,501 ms の表示を小数 1 桁にして、別の項目だけ保存 | 1,501 ms を保持。比較と変更確認には保存単位の値を使用 |
| `0.0005` を入力 | 逆変換してから順変換すると入力値と一致しないため `InputError` は `Inexact`。値は直前の 2,250 ms |
| `-` または `2147483.648` を入力 | 未完成は `Format`、範囲外は `Overflow`。訂正するまで保存を停止 |
| 入力不正のままミリ秒へ切替 | ミリ秒欄には直前の有効値を表示。`InvalidText` と `InvalidUnit` に原文と `s` が残り、秒に戻して訂正可能 |

単位ごとに異なる識別子を使います。例では小数点はピリオドです。`de-DE` なら `2,25` と入力します。正確な十進数には `decimal` を選び、変換先の範囲を守る純粋な関数を指定します。独自の解析関数では不正な表記を `FormatException`、桁あふれを `OverflowException` で知らせます。その他の例外は呼び出し側へ伝わります。丸める前の入力を解析し、null と空欄の対応は明示します。

表示値が `Half`、`float`、`double` の場合、標準の解析では往復書式で入力した有効桁が残ることも確認します。たとえば `2.2500000000000001` は `double` にすると有効桁が失われます。ゼロ以外の入力がゼロになる場合も `Inexact` です。二進浮動小数点の演算自体には精度の限界があります。独自に解析する場合は、その関数で入力原文からの精度低下を検出してください。

## 変更の取消とやり直しを使い分ける {#history}

| 目的 | 呼び出し | 効果 |
|---|---|---|
| 1 項目を戻す | `start.Revert()` | 変更と未変換の文字列を取り消します。 |
| 下書き全体を戻す | `edit.Revert()` | 未確定の変更をすべて破棄します。 |
| 直前の操作を取り消す | `edit.Undo()` | `CanUndo` なら 1 操作前の下書きに戻ります。 |
| その操作をやり直す | `edit.Redo()` | `CanRedo` なら再適用します。新たに編集するとやり直し履歴は消えます。 |

履歴は既定で無効です。`EnableHistory(5)` で現在の下書きから記録を開始し、`EnableHistory(0)` で消去して記録を止めます。

{{code:editHistory}}

同期処理の [`Batch`](../api/editing-editsession-2/#member-batch) は **1 操作**です。Undo で (9, 17)、Redo で (10, 21) になります。例外で一括操作は取り消されます。入れ子にはできません。

<details><summary>候補を原本と比較する · 差分は 2 項目</summary>
{{code:editDiff}}
</details>

## 構築と保存の条件を確認する {#commit}

**[`TryBuild`](../api/editing-editsession-2/#member-trybuild) は構築できるかだけを調べます。** [予約の例](#input)で外部更新や未完了の検査がないとき、アプリの保存関数が呼ばれる条件は次のとおりです。

| 下書き | TryBuild | 検証 | 保存関数 |
|---|---|---|---|
| (9, 17) 変更なし | true、原本 | 問題なし | 呼ばない |
| (11, 17) | true | 問題なし | 通常の確定で呼ぶ |
| 11 の後に `"-"` | false | 依存する規則は保留 | 未変換の入力で停止 |
| (18, 17) | true | 順序のエラー | 確認済みでも停止 |
| (10, 21) | true | 警告のみ | 警告の確認後に呼ぶ |

[`CommitAsync`](../api/editing-editsession-2/#member-commitasync) は警告でも止まります。警告を示して利用者の確認を得てから、同じ下書きで [`CommitConfirmedAsync`](../api/editing-editsession-2/#member-commitconfirmedasync) を呼びます。どちらも下書きと構築後の候補を検査します。インスタンスを必要とする属性や `IValidatableObject` で構築後に保存が止まる場合があります。

<details><summary>保存関数と初回の CommitAsync のコード</summary>
{{code:editCommit}}
</details>

例では利用者の確認を再現します。メモリ上の保存関数 `Save` は 1 回目の呼び出しを拒否し、2 回目を受け入れます。

{{code:editConfirmed}}

| (10, 21) での操作 | 保存関数の累計呼出回数 | 結果 |
|---|---:|---|
| 通常の確定 | 0 | 警告で false |
| 確認後に確定 | 1 | 保存関数が null を返すと確定は false。下書きが残る |
| 確認済みで再試行 | 2 | 保存関数が (10, 21) を返すと確定は true |

保存関数はサーバー側の補正も含め、保存先が受け入れたモデルを返します。成功すると履歴が消え、`edit.Original` が更新されます。項目を取り直してください。最初に渡した `original` は (9, 17) のままです。

例えば、子の終了時刻を変えると、親の期限超過が構築時に初めて分かる場合があります。検証を有効にしていると、確定処理や `ValidateAsync` は保存や外部検査の前に止まり、次の編集まで違反を表示できます。例外には親子の経路がないため、`Validation.Issues` の対象は `$`、`Problems` の `Target` は空文字です。画面全体のエラー欄に `GetMessage(culture)` を表示します。

<details><summary>構築時の例外、競合、再試行の注意点</summary>
<p>未変換の入力があると <code>TryBuild</code> は false を返し、エラー出力に <code>FormatException</code> が入ります。<a href="../invariants/#create">検証付きファクトリ</a>を使うモデルでは、<code>validation: false</code> でも不変条件を検証します。違反時は <code>TryBuild</code> が false を返し、エラー出力に <code>InvariantException</code> が入ります。保存関数は呼ばれません。<code>expected</code> で指定した構築時の例外も false にできます。ほかの例外は呼び出し側に伝わります。</p>
<p>保存関数を呼ぶ前に確定が false になることがあります。呼び出しの有無も確認します。<a href="#external">外部更新や必須の検査の未完了</a>ではどちらの確定も止まります。キャンセルや予期しない例外は呼び出し側に伝わる場合があります。失敗しても下書きは残ります。書き込みが完了した可能性があれば再試行前に保存先の版を確認します。認可、サーバーでの再検証、競合検出、永続化はアプリが担当します。<a href="{{github}}/examples/EditingStorage/ShipmentFile.cs">ファイル保存の例</a>。</p>
</details>

## 空き状況の確認と外部更新への対応 {#external}

| 検査 | 入力 | 結果の例 |
|---|---|---|
| [`ValidateWith`](../api/editing-editsession-2/#member-validatewith) | 下書きの項目を同期的に検査 | 開始 7 時は営業時間外。外部への問い合わせは保留 |
| [`ValidateWithAsync`](../api/editing-editsession-2/#member-validatewithasync) | `await session.ValidateAsync()` で不変の候補を検査 | 10 時は予約済み。**エラー付きで完了** |

{{code:editCheck}}

同じ種類の関数を再登録すると前の関数を置き換えます。対象が項目なら `field.Problem(...)`、セッション全体なら空の対象を使います。非同期検査を登録すると、現在の下書きでの検査完了が保存に必要です。

| [`AsyncState`](../api/editing-editcheckstate/) | アプリの処理 |
|---|---|
| `Disabled` | 未登録です。登録を解除するには null を渡します。 |
| `Required` | 入力不正、手元のエラー、外部更新を解消します。変更後は再度 `ValidateAsync` を呼びます。 |
| `Pending` | 完了を待ちます。古い応答は反映されません。 |
| `Completed` | `Problems` を調べます。エラーがあれば保存できず、警告には確認が必要です。 |
| `Failed` | 例外に対処して再試行します。実行中の検査をキャンセルすると `Required` に戻ります。 |

[在庫の変更例]({{github}}/tests/EditingContracts/NestedRows.cs)では、合計の上限が **20**、2 拠点の在庫が **11 と 9** です。1 回の `Batch` で在庫を **12 と 10**、上限を **22** に変更すると、1 回の Undo で 3 項目すべてが戻ります。同じ在庫数と上限 **21** を貼り付けると、貼り付け全体が拒否されます。

保存開始の `Changed` 通知で `Refresh()` を呼ぶと、設定済みの非同期検査は `Required` に戻ります。どちらの確定方法でも保存関数は呼ばれません。下書きを保ったまま `ValidateAsync()` を再実行し、警告を確認してから再試行してください。書き込みがすでに始まっている場合は、保存先で最新の条件を確認します。

{{code:editExternal}}

`ObserveExternal` は原本と参照を比較します。別のインスタンスなら `ExternalUpdate` に保持し、下書きの開始時刻は **11** のまま、保存は止まります。統合前に両者を比較してください。[`ReloadExternal()`](../api/editing-editsession-2/#member-reloadexternal) は下書きと履歴を破棄して (8, 16) を採用し、以前の項目への参照を無効にします。残す変更はアプリで再適用します。

## 格納順を変えずに一覧を絞り込み、並べ替える {#grid}

最初の 2 点に対して [`RowView`](../api/editing-editsession-2/#member-rowview) で X が正の行を選び、降順に並べます。

{{code:editViews}}

**画面の先頭は B (20)、格納順の先頭は A (10)** です。`Rows()` はその時点の対象行と順序を取得し、項目は下書きに連動します。編集後は再度呼びます。添字で取得する前に結果が空か確認してください。

ヘッダー操作を自作の画面や集計と共有する場合も、同じ `view` を使います。次の操作では **B だけ**に絞り、`Clear()` で最初の条件に戻します。

{{code:headerQuery}}

**1 列で複数の値を選ぶ**　[`FilterAny`](../api/editing-editrowview/#member-filterany) には一致させたい値を 100 件まで渡せます。次の例では **A だけ**が残ります。該当行のない 30 も受理した一覧に残ります。

{{code:multipleValues}}

値なしは `null` 要素、空文字列は `""`、文字列の null は `"null"` で指定します。等しい値は 1 種類にまとめます。`FilterValues(x)` が空なら単独の条件を `FilterText(x)` で確認します。空の一覧を渡すとその列の条件を解除します。不正な値を含む場合や 100 件を超える場合は前の条件を保ちます。

複数列の条件はすべて満たす行を抽出します。数値や日付は格納型と表示カルチャで解析し、比較演算子、`null`、`!null`、文字列の部分一致 `~pen` が使えます。空欄で解除し、不正な入力では前の条件を保ちます。表示が 2.25 秒でもミリ秒列の条件は `>=2250` です。並べ替えとグループ化も丸める前の保存値を使います。昇順は null が先頭、同順位は元の抽出順です。`GroupBy` は指定順に階層を増やします。

`Project` に閲覧とコピーの権限、行の表示条件、カルチャを渡します。`Rows()` には折りたたんだ行や画面外の行も含まれます。アクセス制限は集計前にアプリで適用してください。集計は `view.Changed` と `session.Changed` の両方で再取得し、終了時に購読を解除します。

[子表の例]({{github}}/tests/EditingContracts/NestedRows.cs)では `RowView` の引数で親行をキーで選びます。親行を削除すると、残った表に対する `Project` は null を返します。削除を取り消すと子表の並べ替えも復元されます。`Rows()` は親行が存在するときだけ呼び出します。外部のデータを読み直したら項目に結び直します。

<details><summary>外部グリッドに接続し、ページをまたいで集計する</summary>
<p>列の選択は下書きと別にアプリで管理します。閲覧とコピーを許可された列で、行の権限を先に適用し、値の候補、件数、合計を求めます。A と B なら 2 件、合計 30、平均 15 です。該当がなければ平均は null です。</p>

{{code:gridSummary}}

<p>アプリには Schema の項目 ID、条件の文字列と解析に使うカルチャを記録します。復元時に列の存在と権限を確認し、条件を適用してから並べ替えます。この例では降順の 1 列だけを復元します。復元できない条件は使わず、以降の表示でも毎回、許可した行だけを対象にします。列の配置や選択には外部グリッドの標準機能を使い、表示位置を保存先のキーに使わないでください。</p>

{{code:gridAdapter}}

</details>

<details><summary>セッションの生成、グループ化、抽出結果</summary>
<p>生成される <a href="../api/editing-editdefinition-2/">Editor()</a> は <code>Schema</code> とセッションの生成処理をまとめます。<code>editor.Begin(before)</code> は <code>BeginEdit(before)</code> と同じ初期状態です。並べ替えキーを取らない場合は格納順のままグループ化します。同順位なら格納順を保ち、グループは最初に現れた順です。グループ名には閲覧可能な情報だけを使います。<code>Project(rows)</code> は別の表なら null、該当行がなければ空の一覧を返します。</p>
</details>

### ルートの ID またはパスから探す {#search-columns}

[サービス設定の例](../examples/#review)の `before` を使い、`Service` に `GenerateStructureEdits` を付けます。ここでは両方のルートを表示できます。[`Search`](../api/editing-editrowview/#member-search) には、アプリで閲覧とコピーを許可した文字列型の列の ID だけを渡します。

{{code:searchRoutes}}

`STAT` がパス `/status` に一致し、**`health` が見つかります。** 待ち時間は 500 ms なので、1,000 ms 以上の条件も加えると **0 件**です。数値型の待ち時間を検索対象にすると `false` が返り、[`SearchText`](../api/editing-editrowview/#member-searchtext) は `STAT` のままです。`null` または `""` で検索だけを解除すると **`pay`** が残ります。

入力文字列が指定した列のどれかに含まれ、すべての列フィルターも満たす行を抽出します。入力時のカルチャで大文字と小文字を区別せずに検索します。検索対象の指定がない場合や不明な列 ID を渡した場合は `false` を返し、前の検索条件を保ちます。最新の権限で `Project` を呼び直してください。検索対象の 1 列でもコピーできなくなるか、値の計算に失敗すると、検索条件全体が解除されます。

## 自作の入力部品で編集とコピーを制限する {#permissions}

[`Bind`](../api/editing-editfield-1/#member-bind) で権限、表示書式、必要なら変換関数を指定した [`EditCell`](../api/editing-editcell/) を作ります。[`Restrict`](../api/editing-editaccess/#member-restrict) は親子で厳しい方の制限を適用します。

| [`EditMode`](../api/editing-editmode/) | 表示とフォーカス | コピー | 入力 |
|---|---|---|---|
| `Hidden`（既定） | 非表示 | 不可 | 不可 |
| `Disabled` | 表示のみ | 不可 | 不可 |
| `ReadOnly`（読み取り専用） | 両方可 | `AllowCopy` なら可 | 不可 |
| `Editable` | 両方可 | `AllowCopy` なら可 | 変換関数があれば可 |

{{code:editAccess}}

コピーの結果は **20** です。**5** を貼り付けると画面上の B は A の下に移り、セルは引き続き B を指します。権限を変えて `Refresh()` すると `ReadOnly` で貼り付けが止まり、`AllowCopy: false` で `Copy()` は null を返します。これは画面の制限です。直接の `Set` を含め、データへのアクセスと保存はアプリで認可します。

<details><summary>直接入力と範囲貼り付けの違い、グループ列の要約</summary>
<p><code>Input</code> は未変換の文字列も保持します。<a href="../api/editing-editrange/">EditRange</a> は表示順で空でない矩形を固定します。選択や原本が変わったら作り直します。コピーには全セルの許可が必要です。タブ区切りの貼り付けは全体を反映し、失敗時は全体を戻します。<a href="../api/editing-pasteresult/">PasteResult</a> で成功、形状の不一致、拒否、不正な値、古い参照を区別します。</p>
{{code:editColumn}}
<p>列には <code>All()</code> を使います。<code>FieldId</code> は特定の行の指定を拒否します。<a href="../api/editing-editsession-2/#member-groupcolumn">GroupColumn</a> で要約を作るとき、<code>Format</code> は欠損、入力不正、コピー禁止のセルの文字列を渡しません。コピーを許可すると要約は「—」から「5」になります。</p>
</details>

## 複数の画面を連動させる {#integrate}

1 つのセッションを共有します。`RevertAll()` で A と B を戻してから A の X を 25 に変えると、別のプレビューの先頭も **B から A** に変わります。

{{code:editObserve}}

[`Changed`](../api/editing-editsession-2/#member-changed) は通知元のスレッドで同期的に呼ばれます。書き込みは直列に実行し、`IsSaving` の間は待ちます。画面更新は UI スレッドに渡し、破棄時に購読を解除します。権限などの外部条件が変わったら `Refresh()` を呼びます。検証結果のキャッシュも無効になります。

<details><summary>汎用エディターと処理コスト</summary>
<p>型が決まっていれば <code>Fields</code> を使います。汎用の描画処理では <code>IEditFields.Visit</code> に <a href="../api/editing-ieditvisitor/">IEditVisitor</a> を渡し、編集項目、遅延取得する表示値、グループ、表を分けます。<code>EditMember.Id</code> は配置、<code>Address</code> は行を含む位置を識別します。<a href="{{github}}/tests/EditingContracts/Program.cs">実装例</a>。</p>
<p>下書きは変更した枝を記録し、未変更のオブジェクトを再利用できます。変更した一覧の再構築時は新しい配列を確保します。履歴は下書きの状態をコピーします。編集中は問題のない未変更の原本行や、入力が変わらない規則の結果を再利用できます。検証が有効な場合、貼り付けと確定では全行を検査します。<a href="../performance/">性能の測定</a> · <a href="{{github}}/tests/EditingContracts/DeclaredValidation.cs">検証のテスト</a>。</p>
</details>

<!-- ui -->
セッションの通知に対応する部品を選ぶには、[UI パッケージの比較](../ui/)を参照してください。
<!-- /ui -->

<!-- blazor -->
[Blazor](../blazor/) ではセッションを渡すことも、管理を任せることもできます。WebAssembly で言語を変える場合は、必要なサテライトアセンブリを読み込んでください。[ホストの設定例]({{github}}/eng/BlazorModes/Host/App.razor)。
<!-- /blazor -->
<!-- wpf -->
[WPF](../wpf/) では UI スレッドで `StructureEditor.Create(session)` を使い、終了時にエディターを破棄します。
<!-- /wpf -->
<!-- winforms -->
[WinForms](../winforms/) では UI スレッドで `StructureEditor.Create(session)` を使い、終了時にエディターを破棄します。
<!-- /winforms -->

## 取り込みと下書きで同じ規則を試す {#validate}

[決済サービス](../examples/#service)では最大試行回数 `MaxAttempts` に `[Range(1, 5)]` を指定します。まず **0** を取り込んで検証します。

{{code:validate}}

`validation.IsValid` は false です。範囲違反が 1 件あり、翻訳には [共通の `Range`](../validation/#messages) を使います。この項目だけ文言を変えるには `Retry_MaxAttempts_Range` を追加します。

| 生成したセッション | 確認する内容 |
|---|---|
| `Validation` | 宣言した規則の検証は既定で有効です。`BeginEdit(original, validation: false)` で外し、後から `EnableValidation()` で有効にできます。 |
| `Problems` | [アプリ独自の検証と非同期検査](#external)も含む、項目やセッションの問題です。宣言した規則の文言は [`EditProblem.GetMessage`](../api/editing-editproblem/#member-getmessage) で画面の言語に切り替えます。 |

### 下書きで最大試行回数を訂正する {#draft}

[申請案 A](../examples/#compare) では、待ち時間が延び、最大試行回数も 2 回から 3 回に増えました。[設定の編集画面](../playground/?tab=edit)で、待ち時間の変更を残して最大試行回数を 2 回に戻します。

`Data` と同様に `Service` にも `[GenerateStructureEdits]` を追加します。完全なスキーマを使い、`proposal` に申請案 A を渡します。履歴は 20 操作分を保持します。

{{code:begin}}

アプリは入力欄の整数を `attempts` として渡し、支払いルートを ID で探します。

{{code:edit}}

**0** を入力します。整数なので `TryBuild` でレコードを構築できますが、指定した範囲を外れるため `valid` は false です。「元に戻す」で 3 に戻り、「やり直す」で 0 を再適用します。テキスト入力なら `HasInvalidInput` で変換エラーも確認します。

### 保存を拒否して再試行する {#save}

保存関数はアプリが用意します。ここでは `calls` を 0 から数え、保存の拒否を再現するときだけ `reject` を true にします。null を返すと保存を拒否します。成功時に返した値が次の基準 `edit.Original` になります。

{{code:save}}

| 操作 | 下書き | 保存値 | 保存関数の累計呼出回数 |
|---|---:|---:|---:|
| 0 で保存を試す | 0 | 3 | 0 |
| 2 に直して「保存を拒否」を選ぶ | 2 | 3 | 1 |
| 「B として保存」を選ぶ | 2 | 2 | 2 |

範囲違反があると保存関数は呼ばれません。保存を拒否すると下書きが残ります。成功すると未保存の変更がなくなり、訂正版 B がメモリに保存されます。

[申請案 A と B の比較](../playground/?pair=a-b)では訂正箇所だけが、[本番 r42 と B の比較](../playground/?pair=live-b)では待ち時間の変更だけが分かります。本番は r42 のままです。URL には保存した B の試行回数とタイムアウトが残ります。「リセット」で初期データに戻ります。未保存の下書きと操作履歴はページ移動で失われます。

同じ編集画面でタイムアウトに `0.0005` 秒を入力すると、整数ミリ秒に戻せないため、入力を残して保存を止めます。`2.25` 秒に直して B として保存し、変更点で `TimeoutMs` が `2250` になることを確認してください。
