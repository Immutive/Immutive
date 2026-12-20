# Blazor でフォームと編集可能な表を生成する

`Immutive.StructuralView.Blazor` は一つの[編集セッション](../editing/)から、単一の値には入力欄、グループには見出し付きの区画、一覧には表を作ります。下書きを共有したまま、一つの入力欄を差し替えたり、行の順序を変えたり、別の画面を開いたりできます。

## 表で検証エラーを確認する {#screen}

次の画面では、荷物 **7** の数量を **2** から **0** に変えました。変更したセルが強調され、エラーから該当の入力欄へ移動できます。保存ボタンは無効になり、原本の数量は **2** のままです。

![荷物 2 件を表示する Blazor の表。行 7 の数量は 0 で範囲エラーが表示され、保存ボタンは無効。]({{base}}assets/blazor.ja.png)

[この版のソース一式]({{repozip}})を展開し、[global.json]({{github}}/global.json) の SDK と .NET 10 ランタイムを用意します。ローカルビルドの静的ファイルを配信するため、リポジトリのルートから開発モードで起動します。`http://127.0.0.1:5180/server` を開き、**Japanese** をオンにして **Parcels** を選びます。同じアプリで `/wasm` と `/auto` も試せます。

```sh
dotnet run --project eng/BlazorModes/Host -c Release -- --environment Development --urls http://127.0.0.1:5180
```

## モデルと Razor コンポーネントをつなぐ {#start}

モデル側で [`Immutive.StructuralView.Editing`](../editing/)、UI 側で [`Immutive.StructuralView.Blazor`](../guide/#packages) を参照します。UI パッケージの対象は `net10.0` です。入力と JavaScript 連携のために [`StructureEditor`](../api/blazor-structureeditor-2/) を対話型レンダーモードで使います。既存の自作フォームに Editing を直接組み込むこともできます。

**モデル。** 不変モデルのルートでスキーマと編集コードの生成を指定します。[Shipment.cs の全体]({{github}}/examples/EditingDomain/Shipment.cs)には配送時間帯とリソースの型もあります。キーで行を識別し、範囲属性で数量を制限します。計算した金額は読み取り専用です。

{{code:blazorModel}}

**コンポーネント。** [Editor.razor]({{github}}/eng/BlazorModes/Client/Editor.razor) で `EditingDomain`、`Immutive.StructuralView.Blazor`、`System.Globalization` をインポートします。次の宣言を `@code` に置きます。再描画しても同じセッションを使います。

{{code:blazorSession}}

Razor に次の要素を配置します。言語切替はアプリ側で用意しています。[ホスト側]({{github}}/eng/BlazorModes/Host/App.razor)は `@Assets["_content/Immutive.StructuralView.Blazor/editor.css"]` を使ってパッケージ付属のスタイルシートを読み込みます。

{{code:blazorEditor}}

複数の画面や履歴、独自の操作を使うなら **`Session`** を渡します。単独のフォームなら、**`Schema`** に `Shipment.StructureSchema.Editor()`、**`Value`** に同じスナップショットを渡すと、コンポーネントがセッションを作ります。どちらの指定もないと `InvalidOperationException` になります。どちらの場合も保存には **`OnCommit`** が必要です。

## 入力を訂正して確定する {#save}

| 最初の表での操作 | 結果 |
|---|---|
| 先頭の数量に **0** を入力して Tab | 1～999 の範囲を外れます。メッセージを選ぶと入力欄にフォーカスが移ります。数値に変換できない文字列も訂正用に残り、保存できません。 |
| **4** に直して Tab | 金額は **20** になります。「変更前」を開くと **2**、「変更確認」を開くと変更 1 件が表示されます。 |
| アプリの **Undo**、**Redo** を順に押す | エラーが戻り、再び解消します。アプリが `edit.EnableHistory(8)` で履歴を有効にしています。 |
| **保存** を押す | 確定した数量は **4** になり、未確定の変更と履歴が消えます。この例での保存先はメモリです。 |

[`CommitEdit<T>`](../api/blazor-commitedit-1/) コールバックは候補とキャンセルトークンを受け取ります。サーバーで権限、保存済みの版、検証規則を再確認します。成功したら実際に受け入れた値を返し、拒否して下書きを残すなら `null` を返します。警告があるとボタンは「警告を確認して保存」に変わります。エラー、未解決の外部更新、未完了の非同期検証があると保存できません。

`ArgumentException`、キャンセル、`ExpectedError` が認識した例外は保存失敗として表示します。例えば HTTP 通信の失敗を扱うなら `ExpectedError="@(e => e is System.Net.Http.HttpRequestException)"` と指定します。それ以外の例外は呼び出し側へ伝わります。「すべて元に戻す」で変更を破棄し、矢印ボタンで 1 項目だけ戻せます。

## 一つの下書きを二つの配置で表示する {#layout}

アプリの **Customize** をオンにすると、二つ目の画面が開きます。一つ目で **基本** を選び、二つ目の備考を **Box** から **Bag** に変えて Tab を押します。両方の値が **Bag** に変わります。保存処理は一つ目だけに設定しています。「すべて元に戻す」はどちらから実行しても両方に反映されます。

![二つ目の画面。読み取り専用の送料、複数行の備考、2 列の配送時間帯、荷物 8 から始まるページ付きの表。]({{base}}assets/blazor-form.ja.png)

{{code:blazorSecond}}

`EditMode` には `Immutive.StructuralView.Editing` をインポートします。この [`EditorLayout<T>`](../api/blazor-editorlayout-1/) は[表の抽出と並べ替え](#grid)と[備考の入力テンプレート](#input)を組み合わせています。

{{code:blazorLayout}}

| 目的 | 設定と結果 |
|---|---|
| 配置を変える | `Columns` は 1～8 列です。`Flatten` は既定のグループ分けを外します。[`FieldStyle`](../api/blazor-fieldstyle/) の `Tab`、`Group`、`Order`、`Label`、`Hint`、`Placeholder` で項目ごとに調整します。順序は小さい数が先です。 |
| 変更に印を付ける | `ChangedClass` にアプリ側の CSS クラス、`ChangedMark` に目印を指定します。「変更とエラーのみ」で表示を絞れます。 |
| 操作を制限する | `Access` から [`EditAccess`](../api/editing-editaccess/) を返します。`ReadOnly` はフォーカス可、`Disabled` は不可、`Hidden` は非表示です。コピーの可否は `AllowCopy` で指定できます。親の制限は子にも及びます。変更後に編集権限を失った項目があると、その画面での保存が止まる場合があります。 |
| 画面独自のチェックを加える | `Error` でその画面だけのメッセージを指定します。全画面で守る規則は [Validation](../validation/) に置きます。 |

## 一つの入力欄だけを差し替える {#input}

真偽値にはチェックボックス、通常の列挙型には選択リスト、対応するフラグには複数のチェックボックス、`DateOnly` には日付欄ができます。変換処理がない型は読み取り専用です。列全体の変換を変えるには [`Convert`](../api/blazor-editorlayout-1/#member-convert) に代表する項目と、カルチャを受け取る書式設定・解析の関数を渡します。

要素そのものを変えるときは `FieldStyle.Template` を使います。備考が編集可能なとき、テンプレートは [`EditorInput`](../api/blazor-editorinput/) を受け取ります。

{{code:blazorNote}}

エラーから入力欄に戻れるよう、ID、ラベル、エラーとの関連付け、要素への参照を保ちます。`Text` は変換できなかった入力も返します。`Input` は権限を確認し、変換に成功したかを返します。変換できても検証規則に違反することがあります。テンプレートから下書きに直接代入する操作はありません。

## 表の抽出、移動、コピーと貼り付け {#grid}

- **ソート、フィルタ、グループ化。** 上の [`RowView`](../api/editing-editsession-2/#member-rowview) は単価 5 以上を高い順に並べ、数量でまとめます。最初は単価 9 の荷物 8 です。一つ目の画面で荷物 7 の単価を 4 に変えると、二つ目の表からその行が消えても「変更確認」に変更が残ります。`PageSize = 1` は 1 ページ 1 行、0 は全行です。抽出や並べ替えをしても格納順は変わりません。条件の入力欄やコンテキストメニューはアプリで用意します。
- **行の表示制限。** 表示してよい行は `ShowRow` で指定します。キーなしのリストでは識別子が下書き内だけで有効です。通常の抽出は「絞り込み対象外も表示」で解除できるため、権限の制御には使えません。グループの見出しにも表示を許した値だけを使います。
- **詳細を開く。** 行内のグループにはセッションの [`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) を使い、`GroupColumns` に渡すと、要約から項目を開けます。詳細内に別のグループ列や表は置けません。繰り返しの子表は既定ではタブに分かれます。`Tabs = false` なら親セルのボタンで Enter、子表内の移動は Tab、閉じるときは Esc です。ページと選択範囲は子表ごとに独立します。
- **矩形範囲を転記する。** 現在のページでドラッグまたは Shift＋矢印で選択します。Ctrl+C でタブ区切りの値をコピーし、Ctrl+V で左上のセルから貼り付けます。「範囲のコピーと貼り付け」で位置も指定できます。HTTPS または localhost でクリップボードの利用を許可します。古い範囲、権限不足、入力エラーで貼り付け全体が拒否される場合があります。ページや表示を変えたら再選択します。
- **下書きを出力する。** 「変更確認」から確定前の HTML を取得できます。変換できない入力、編集制限、コピーできない変更があると出力できない場合があります。保存の成否はこのレポートからは分かりません。

### 2 セルの貼り付けを試す {#paste}

初期状態の表で先頭の単価にフォーカスを移し、Shift＋右矢印、Ctrl+C の順に押します。表計算アプリに貼り付けると **5** と **2** が隣り合うセルに入ります。そこで 2 セルを編集してコピーし、Blazor の先頭の単価に貼り付けます。

| 単価と数量 | 荷物 7 の結果 |
|---|---|
| **7** と **0** | 数量のエラーで両方の変更が拒否されます。単価は **5**、数量は **2** のままです。 |
| **7** と **3** | 両方の値が下書きに入り、「変更確認」に 2 件表示されます。`draft-changes.html` をダウンロードできます。 |

## 再描画、言語切替、破棄 {#lifecycle}

**下書きの寿命に合わせてセッションを管理します。** コンポーネントが `Changed` を購読し、破棄時に Blazor が [`Dispose`](../api/blazor-structureeditor-2/#member-dispose) を呼ぶと購読と表の連携用参照が解除されます。別の集計欄を持つならアプリ側でも購読し、`InvokeAsync(StateHasChanged)` で更新して終了時に購読を解除します。書き込みは直列に行います。コンポーネントがセッションを作った場合、編集中に別の `Value` が届くと、取消後に再読込するよう促します。`WarnOnLeave` は既定で有効です。二つ目の画面では重複した確認を省きます。接続が失われた後の下書きの復元は別途実装します。

**表示言語と数値書式を分けられます。** 文言は `Language`、値の変換は `Culture`、`EditorLabels.Save` などのキーの解決には `Labels` を使います。`ProblemText` で検証文言を調整できます。例えば `p => p.Warning ? "⚠ " + p.GetMessage(Language) : p.GetMessage(Language)` とすれば警告に印が付きます。画面固有の項目名は `EditorLayout.Translate` で変えられます。この例は荷物の項目に日本語のリソースを用意しています。表の名前 **Parcels** はモデルの表記を使います。

WebAssembly では対応するサテライトアセンブリを起動時に読み込みます。この例では日本語を指定し、英語は既定のリソースを使います。[ブラウザー検査]({{github}}/eng/verify_blazor.py)では .NET 10 と 11 で Server、WebAssembly、Auto を確認し、Auto は WebAssembly 取得後の再訪時にも操作します。

[UI パッケージを比較する](../ui/) · [Blazor アプリの全体]({{tree}}/eng/BlazorModes) · [Editing で独自の画面を作る](../editing/)
