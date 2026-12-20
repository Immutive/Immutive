# Editing · 不変モデルを編集する

不変のスナップショットを原本にして**セッション**を開きます。**下書き**に変更と入力途中の文字列を残し、差分を確認して、アプリが保存に成功した時点で新しいスナップショットを受け入れます。コンソール、自作の画面、別パッケージの UI で同じ手順を使えます。

訂正する値が 1 つなら C# の `with` 式でも十分です。複数の画面で入力値、操作履歴、保存を止めるエラー、保存拒否後に残す変更を共有する場合に、編集セッションが役立ちます。

## UI を使わずに座標を 1 つ変える {#point}

モデルのプロジェクトで [`Immutive.StructuralView.Editing`](../guide/#packages) を参照すると、[Core](../core/) と生成器、[Validation](../validation/) も入ります。`Immutive.StructuralView` とモデルの名前空間を使います。入力部品との連携や検証結果の処理には `Immutive.StructuralView.Editing` も使います。

<!-- next -->
[同じ版の開発ソース](../guide/#packages)を使ってください。Editing は v1.0 に向けて[検証中](https://github.com/Immutive/StructuralView/issues/171)です。
<!-- /next -->

[`Data`](../concepts/#model) の `[GenerateStructureSchema("data")]` に [`GenerateStructureEdits`](../api/generatestructureeditsattribute/) を併記します。[入力](../concepts/#inputs) `before` には点 A (10, 1) と B (20, 2) が入っています。

{{code:basicEdit}}

**`original` は 10、`draft` は 15** です。原本の点は変わりません。`BeginEdit` には完全なスキーマを渡します。`Select` で絞ると必要な項目が欠けるおそれがあるため、選択後のスキーマは拒否されます。生成された `Fields` で現在の下書きを操作します。メソッドの全体は [Basic.Edit]({{github}}/website/sample/Basic.cs) にあります。項目の値の変更は `IsChanged`、セッション全体の変更は `HasChanges` で確認できます。スキーマの比較規則で原本と等しい値を X に設定すると、置き換えは取り消されます。

| 目的 | 読む箇所 |
|---|---|
| 要素を追加・削除・移動する | [値の一覧](#values)と[キー付きレコード](#nested) |
| 変換できない入力を保持する | [入力と検証](#input) |
| 一連の変更を確認する、取り消す | [履歴と差分](#history) |
| 保存する、警告や競合に対応する | [確定](#commit)と[外部更新](#external) |
| 自分の画面を作る | [一覧の表示](#grid)、[権限とコピー](#permissions)、[変更通知](#integrate) |

## 同じ値が二つあるときは位置で選ぶ {#values}

`[5, 5]` の後ろの値だけを 6 にします。値に ID がないので、0 から数えた位置を指定します。一覧の型には `System.Collections.Immutable` を使います。

{{code:listModel}}

{{code:listEdit}}

[サンプル一式]({{base}}sample.zip)を展開し、展開先で `dotnet run --project website/sample -- --lists` を実行します。最初の 4 行に原本、下書き、Undo、Redo の結果が、最後の 2 行に次のレイヤーの例が表示されます。コードは [Lists.cs]({{github}}/website/sample/Lists.cs) にあります。

原本は `[5, 5]`、下書きは `[5, 6]` です。`edit.Undo()` で元に戻し、`edit.Redo()` で変更をやり直せます。

- `ByIndex(1)` は**呼んだ時点の下書きの格納順**で 2 番目を指します。取得済みの項目は同じ下書き内で要素を移動してもその要素を指します。一覧の操作には `Add`、`RemoveAt`、`Move`、`RevertAll` を使います。削除や保存成功後は項目を取り直してください。
- `Move(1, 0)` で二つの 5 を入れ替えると、下書きには元に戻せる移動が残ります。前後の値を位置で比較すると差分は 0 件です。異なるスナップショット間でも同じ行を追うには、モデルに固定キーを持たせます。
- 一覧全体の規則は下書きから候補を構築したときに評価します。問題の表示には閲覧制限を適用してください。表だけを置く場合は、アプリ側で `session.Problems` の概要を表示します。

## 親が違う二つの点 A を区別する {#nested}

前面と背面のレイヤーにそれぞれ点 A があります。レイヤーと子の両方を指定します。

{{code:layers}}

{{code:nestedEdit}}

背面の X だけが 20 から 25 になり、前面は 10 のままです。移動後も両方のキーで対象を識別できます。キーは同じ親の中で一意かつ固定の値にし、null は使えません。原本の行を削除しても、確定まではそのキーを再利用できません。

一段の例として、`var session = Data.StructureSchema.BeginEdit(before);` で [`Data` のセッション](#point)を開き、`var rows = session.Fields.Items;` で一覧を取得します。[`EditRows`](../api/editing-editrows-3/) では、行内の変更と一覧自体の変更を別々に取得できます。

{{code:editRows}}

`structural` には、位置 0 の A の削除と位置 1 への C の追加が記録されます。B の相対順は変わりません。`Revert("A")` で A を復元し、`RevertAll()` で一覧全体を戻します。項目の変更や変換できない入力がある行は `PendingRows()`、追加・削除・移動と[変更前後の位置](../api/editing-rowchange-1/)は `Changes()` で調べます。キー付き行の移動は `Move(key, newIndex)` です。

## 入力文字列、型付きの値、規則違反を区別する {#input}

続くコンソールの例では [HourRange](../validation/#rules) を使います。各時刻の範囲のほかに 2 つの規則があります。開始時刻は終了時刻より前でなければなりません。終了時刻が 20 を超えると警告が出ます。

{{code:editModel}}

[サンプル]({{base}}sample.zip)を展開して次のコマンドを実行すると、[EditTour.cs]({{github}}/website/sample/EditTour.cs) が UI やデータベースを使わずに以下の結果を検査します。

```sh
dotnet run --project website/sample -- --editing
```

{{code:editInput}}

[`SetInput`](../api/editing-editfield-1/#member-setinput) は指定した変換関数を呼びます。文字列 `"-"` はまだ整数に変換できません。`parsed` は false、`InvalidText` は `"-"`、最後に入力できた `Value` は **11** のままです。その項目を使う規則の判定は保留します。`Problems` が空でも `HasInvalidInput` が true の間は構築と保存が止まります。

{{code:editBuild}}

`Set(18)` で未変換の文字列が消えます。レコードは `(18, 17)` で構築できるので **`built` は true** です。順序の規則に違反するため、`Validation.Issues` には違反が 1 件、`Problems` には項目ごとの問題が 2 件あります。警告を確認済みにしても保存関数は呼ばれません。

生成版のセッションでは宣言した規則が既定で有効です。`BeginEdit(original, validation: false)` で宣言した規則の検証を外し、`EnableValidation()` で後から有効にできます。宣言した規則の結果は `Validation`、手動・非同期の検証も合わせた問題は `Problems` で確認します。[`EditProblem.GetMessage`](../api/editing-editproblem/#member-getmessage) で宣言した規則の文言を画面ごとの言語で取得できます。

## 一括操作を元に戻す、差分を確認する {#history}

{{code:editHistory}}

`start.Revert()` でその項目の変更と未変換の文字列を取り消します。`EnableHistory(5)` でこの時点から履歴を開始します。同期処理の [`Batch`](../api/editing-editsession-2/#member-batch) で 2 項目を一度に変更します。Undo で (9, 17) に戻り、Redo で (10, 21) になります。処理中に例外が発生すると、一括操作中の下書きへの書き込みが取り消されます。`Batch` は入れ子にできません。

{{code:editDiff}}

`count` は **2** です。操作の回数にかかわらず、最後に受け入れた原本と現在の候補を比較します。ボタンの有効・無効には `CanUndo` と `CanRedo` を使います。Undo 後に別の編集をすると、やり直す履歴は消えます。`edit.Revert()` で下書きの変更をすべて取り消し、`EnableHistory(0)` で履歴を無効にできます。

## 保存するタイミングを決める {#commit}

| 呼び出し | 確認できること | 処理が止まる条件 |
|---|---|---|
| [`TryBuild`](../api/editing-editsession-2/#member-trybuild) | 保存せずに確認用の候補を返します。変更がなければ原本を返します。 | 未変換の入力があると false と `FormatException` が返ります。`expected` で指定した構築時の例外も false にできます。その他の例外は呼び出し側に伝わります。 |
| [`CommitAsync`](../api/editing-editsession-2/#member-commitasync) | 下書きと構築後の候補を検査し、アプリの保存関数を呼びます。保存先が受け入れたときに true を返します。 | 変更なし、未変換の入力、保留中の外部更新、必要な検査の未完了、エラー、警告、保存関数の null で false を返します。 |
| [`CommitConfirmedAsync`](../api/editing-editsession-2/#member-commitconfirmedasync) | 警告を示して確認を得た後、その警告を許容して保存します。 | ほかの検査は同じです。利用者への確認はアプリが行います。 |

以下のメモリ上の保存関数は、最初の呼び出しを拒否して 2 回目を受け入れます。終了時刻が 21 のため、最初の保存操作は警告で止まり、**`calls` はまだ 0** です。

{{code:editCommit}}

同じ下書きについて警告の確認と再試行を再現します。

{{code:editConfirmed}}

`accepted` は false、`pending` は true です。再試行で保存に成功すると、`edit.Original` は (10, 21) になり、履歴は消えます。最初に渡した `original` は (9, 17) のままです。保存関数からは、サーバー側の補正も含めて保存先が受け入れた値を返します。成功後は項目を取り直します。

戻り値の false だけでは保存先で失敗したかは分かりません。セッションの状態と保存関数が呼ばれたかを確認してください。キャンセルや予期しない例外は呼び出し側に伝わることがあります。失敗しても下書きは残ります。書き込みが完了した可能性があれば、再試行前に保存先の版を調べます。認可、サーバーでの再検証、競合検出、永続化はアプリが担当します。[ファイル保存の例]({{github}}/examples/EditingStorage/ShipmentFile.cs)。

## 空き状況の確認と外部更新への対応 {#external}

{{code:editCheck}}

[`ValidateWith`](../api/editing-editsession-2/#member-validatewith) は宣言した規則と併用するアプリの検証関数を登録します。下書きの項目を指定するには `field.Problem(...)`、セッション全体には空の対象を使います。再登録すると前の関数を置き換えます。インスタンスを必要とする属性や `IValidatableObject` は確定時に構築後の候補で実行するため、事前検査に合格しても確定時にエラーになることがあります。

[`ValidateWithAsync`](../api/editing-editsession-2/#member-validatewithasync) を登録すると、現在の下書きに対する検査が必須になります。予約サービスを模した例では、10 時の検査は**エラー付きの `Completed`** です。`Problems` を確認します。開始時刻を変えると前の結果が無効になるため、保存前にもう一度 `ValidateAsync` を呼びます。

| [`AsyncState`](../api/editing-editcheckstate/) | アプリの処理 |
|---|---|
| `Disabled` | 非同期検査は未登録です。登録を解除するには null を渡します。 |
| `Required` | 手元で検出したエラーを直して検査を実行します。 |
| `Pending` | 完了を待ちます。古い検査結果が新しい下書きに反映されることはありません。 |
| `Completed` | 問題を確認します。エラーがあれば保存は止まります。 |
| `Failed` | 例外に対処して再試行します。現在の検査をキャンセルすると `Required` に戻ります。 |

{{code:editExternal}}

`ObserveExternal` は渡されたインスタンスと原本を参照で比較し、異なる場合は `ExternalUpdate` に保持します。下書きの開始時刻は 11 のままで、保存は止まります。下書きと届いた値を比較してから選択肢を示します。[`ReloadExternal()`](../api/editing-editsession-2/#member-reloadexternal) は下書きと履歴を破棄して (8, 16) を採用し、以前の項目への参照を無効にします。競合した変更をどう統合するかはアプリが決めます。

## 格納順を変えずに一覧を並べ替える {#grid}

最初の 2 点に戻ります。[`RowView`](../api/editing-editsession-2/#member-rowview) でセッションの表の絞り込み、並べ替え、グループ化ができます。この例では絞り込んでも 2 点とも残ります。実際のアプリでは添字で取得する前に結果が空かを確認してください。

{{code:editViews}}

生成される [`Editor()`](../api/editing-editdefinition-2/) は `Schema` とセッションを開く `Begin` をまとめて渡すときに便利です。ここで `editor.Begin(before)` は先ほどの `BeginEdit(before)` と同じ初期状態を作ります。

X が 20 の B が画面の先頭です。格納順の先頭は A のままです。`Rows()` はその時点の対象行と順序を取得し、各項目は下書きに連動します。編集後は再度呼びます。並べ替えキーを取らないオーバーロードでは格納順のままグループ化に進みます。同順位なら格納順を保ち、グループは最初に現れた順に並びます。`Project(rows)` は別の表なら null、該当行がなければ空の一覧を返します。グループ名には閲覧可能な情報だけを使います。

## 自作の入力部品をつなぎ、画面の権限を設定する {#permissions}

{{code:editAccess}}

[`Bind`](../api/editing-editfield-1/#member-bind) でアクセス権、表示用の書式、入力の変換を指定した [`EditCell`](../api/editing-editcell/) を作ります。変換関数を省くと編集できません。コピー結果は `"20"` です。5 を貼り付けると画面上では B が A の下に移り、取得済みのセルは引き続き B を指します。権限の変更後は `canCopy` が false になり、貼り付けも拒否され、`Copy()` は null を返します。

| [`EditMode`](../api/editing-editmode/) | 表示 | フォーカス | 入力 |
|---|---|---|---|
| `Hidden`（既定） | 不可 | 不可 | 不可 |
| `Disabled` | 可 | 不可 | 不可 |
| `ReadOnly` | 可 | 可 | 不可 |
| `Editable` | 可 | 可 | 変換関数があれば可 |

[`EditAccess.Restrict`](../api/editing-editaccess/#member-restrict) で親と子の制限を組み合わせます。コピーにはフォーカス可能で `AllowCopy` が有効なことが必要です。直接の `Input` では変換できない文字列も保持します。[`EditRange`](../api/editing-editrange/) は表示順に沿った空でない矩形の選択を固定します。選択や原本が変わったら作り直します。`Paste` はタブ区切りの範囲全体を反映し、失敗時は全体を戻します。[`PasteResult`](../api/editing-pasteresult/) で成功、形状の不一致、権限不足、不正な値、古い参照を区別できます。

{{code:editColumn}}

列は `All()` で全行に対して指定します。`FieldId` に特定の行を指定すると拒否されます。[`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) は表にグループの概要を表示するために使えます。`Format` は欠損、入力不正、コピー禁止のセルの文字列を渡しません。例の概要は「—」で、コピーを許可すると「5」になります。画面の権限はモデルへの直接アクセスや `Set` を制限しません。データの参照権限と保存権限はアプリで確認します。

## 複数の画面を連動させる {#integrate}

1 つのセッションを共有します。例では `RevertAll()` で A と B を元に戻してから、A の X を 25 に変えると、別のプレビューの先頭も B から A に変わります。

{{code:editObserve}}

[`Changed`](../api/editing-editsession-2/#member-changed) は通知元のスレッドで同期的に呼ばれます。書き込みは直列に実行し、画面の更新は UI スレッドに渡します。`IsSaving` の間は変更を避け、画面の破棄時に購読を解除します。権限などの外部条件が変わったら `Refresh()` を呼びます。検証結果のキャッシュも無効になります。

- **汎用エディター**　型が決まっていれば `Fields` を直接使います。汎用の描画処理では `IEditFields.Visit` に [`IEditVisitor`](../api/editing-ieditvisitor/) を渡し、編集項目、遅延取得する表示専用値、グループ、表を分けて扱います。`EditMember.Id` はスキーマ上の配置、`Address` は行を含む下書き上の位置を識別します。[実装例]({{github}}/tests/EditingContracts/Program.cs)。
- **モデルの制約**　編集コードの生成対象は単一値、必須グループ、対応する単一値またはキー付き行の null でない `ImmutableArray<T>` と `IReadOnlyList<T>` です。入力全体を不変かつ非循環に保ち、レコードの一覧にはキーを付けます。[`StructureConstructor`](../api/structureconstructorattribute/) で公開コンストラクターを指定できます。非公開の状態を保持する場合は原本を最初に受け取る public static メソッドに [`StructureFactory`](../api/structurefactoryattribute/) を付けます。引数名と型をメンバーに合わせてください。[両方の例]({{github}}/examples/EditingDomain/Shipment.cs)。
- **処理コスト**　下書きは変更した枝を記録し、未変更のオブジェクトを再利用できます。変更した一覧の再構築時には、新しい配列を確保します。履歴は指定回数を上限に下書きの状態をコピーします。編集中は問題のない未変更の原本行や、入力が変わらない規則の結果を再利用できます。検証が有効な場合、貼り付けと確定では全行を検査します。[性能の測定](../performance/) · [検証のテスト]({{github}}/tests/EditingContracts/DeclaredValidation.cs)。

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

## 応用例　入力範囲を検証する {#validate}

[決済サービス](../examples/#service)では、1 回の支払いに対する最大試行回数を `MaxAttempts` で設定します。この項目には `[Range(1, 5)]` が付いています。最大試行回数が **0** の設定を取り込み、Validation パッケージで検証します。

{{code:validate}}

`validation.IsValid` は false です。`validation.Issues` に範囲違反が 1 件あります。違反の `GetMessage` に表示言語を渡すと、その言語の文言を取得できます。サンプルのリソースキーは `Retry_MaxAttempts_Range` です。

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

[申請案 A と B の比較](../playground/?pair=a-b)では訂正箇所だけが、[本番 r42 と B の比較](../playground/?pair=live-b)では待ち時間の変更だけが分かります。本番は r42 のままです。URL には保存した B の試行回数が残ります。「リセット」で初期データに戻ります。未保存の下書きと操作履歴はページ移動で失われます。
