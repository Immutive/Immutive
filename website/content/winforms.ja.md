# WinForms でフォームと表を作る

Windows Forms アプリに `Immutive.StructuralView.WinForms` を追加すると、下書き全体を扱う `UserControl` と、一覧を扱う `DataGridView` を生成できます。どちらも [Editing](../editing/) のセッションを使います。入力するとセッションが各画面に通知するため、フォームと表を同期するための行のコピーやイベント処理を省けます。

## DataGridView で変更結果を確かめる {#screen}

フォームの二つの Quantity を **3 から 9** と **5 から 0** に変更します。表では Pen に変更の印、Paper にエラーアイコンが付きます。フォームには元の数量と、範囲外の入力の横に `Enter 1 to 99.` と表示されます。

![Windows Forms のフォームと DataGridView。Pen は 9、Paper は 0 で赤いエラーアイコンが付き、両方に保存値へ戻すボタンがある。]({{base}}assets/winforms.png)

Paper の横の **Restore（保存値に戻す）** を押すと、フォームと表の両方で 5 に戻り、Pen は 9 のままです。この操作の間、元のカートの数量は 3 と 5 から変わりません。

Windows で[デスクトップの実行例]({{tree}}/website/ui/Desktop)を試すには、[この版のソース]({{repozip}})を展開します。`global.json` 指定の SDK と .NET 10 デスクトップ ランタイムを用意し、リポジトリのルートで次のコマンドを実行します。

```sh
dotnet run --project website/ui/Desktop -- --winforms
```

`session.Problems` の現在の範囲エラーを [`grid.TryReveal(issue)`](../api/winforms-structuregrid/#member-tryreveal) に渡すと、該当セルを選び、必要なら詳細を開きます。表の抽出対象外なら全項目のフォームで [`editor.TryReveal(issue)`](../api/winforms-structureeditor/#member-tryreveal) を試します。修正済み、非表示、無効の項目などでは `false` が返ります。全体のエラーや移動先のない診断には、閲覧権限を確認した上で要約を用意します。

## Form に生成したコントロールを追加する {#start}

`net10.0-windows` のプロジェクトで `UseWindowsForms` を有効にし、`Immutive.StructuralView.WinForms` を参照します。モデルを別のライブラリに置く場合は、そこで Editing を参照し、Core の生成器を使います。上の実行例には比較用に WPF も含めています。WinForms アプリには[使用する UI だけを追加](../guide/#packages)できます。

{{code:desktopModel}}

[WinFormsDemo.cs]({{github}}/website/ui/Desktop/WinFormsDemo.cs) では `Immutive.StructuralView.WinForms` をインポートします。[`StructureEditor.Create`](../api/winforms-structureeditor/#member-create) にセッションを、[`StructureGrid.Create`](../api/winforms-structuregrid/#member-create) にはさらに表示対象の繰り返しを渡すと、入力欄や列が生成されます。

{{code:winformsBind}}

アプリの起動時に、同じ `using` の有効範囲内で `Application.Run(window)` を呼びます。既存フォームに組み込むには、パネルの `Controls` に例と同じ順で追加します。表の下端への固定が先に適用され、残りをエディターが使います。

## 入力欄を調整してエラーの場所を特定する {#layout}

エディターはスクロール可能な `FlowLayoutPanel` にグループとキー付きの行を縦に並べます。Express のように null を許さない `bool` はチェックボックス、Quantity はテキスト欄になります。キー、計算項目、入力変換に対応しない型は読み取り専用です。表では単一値をテキストセルに表示します。

| 調整したいこと | 方法 |
|---|---|
| 入力部品 | `NumericUpDown` を使うなら `access` で生成欄を隠し、[自分の部品を下書きにつなぎます](../editing/#permissions)。例えば `session.Fields.Items.ByKey(1).Quantity.Set(6)` で値を反映し、`session.Changed` で部品を更新します。生成時に項目ごとの入力部品を選ぶ機能はありません。 |
| 操作権限 | [`EditAccess`](../api/editing-editaccess/) を返す関数を各画面に渡します。`ReadOnly` で参照だけを許可し、`Disabled` で操作を禁止し、`Hidden` で項目を隠します。親の制限も適用されます。条件を変えたら `session.Refresh()` を呼びます。 |
| 書式と文言 | 変換に `culture`、表示言語に `language`、`EditorLabels.Paste` などの文言変更に `labels` を使います。この例の範囲エラーは英語で固定しています。翻訳には[検証のリソース](../validation/#messages)を使います。 |

`x` と入力すると、訂正できるように文字列が保持されて `session.HasInvalidInput` が true になります。`0` は整数に変換できますが、範囲の規則に違反します。この診断は `session.Problems` に入ります。フォームは入力欄の `AccessibleDescription` に、表はセルの `ErrorText` と `ToolTipText` にも診断を反映します。

## 数量を 2 件まとめて貼り付ける {#clipboard}

セルの入力を終えて Pen の Quantity を選び、Ctrl+C を押します。コードでは [`grid.CopySelection()`](../api/winforms-structuregrid/#member-copyselection) で文字列 `"9"` を取得できます。選択が飛び飛びだったり、コピー禁止のセルが含まれたりすると `null` が返ります。

クリップボードに 6 と 4 を 2 行で用意して Ctrl+V を押します。クリップボードを使わずに [`grid.PasteSelection("6\r\n4")`](../api/winforms-structuregrid/#member-pasteselection) で同じ変更を試せます。選択範囲の左上から元の大きさで一度だけ貼り付けます。フォームにも 6 と 4 が表示され、エラーが消えます。

[`PasteResult`](../api/editing-pasteresult/) が `Applied` か確認してください。表をはみ出す場合、キーや要約列にかかる場合、変換や検証に失敗した場合は下書き全体が貼り付け前のままです。行の移動や列の変更後は範囲を選び直します。

選択の外を右クリックすると、そのセルが新たな起点になります。標準の Copy、Paste、SelectAll を残したまま、`ContextMenuStrip` に下書きを取り消す項目を追加できます。

{{code:winformsMenu}}

## 表の生成方法を選ぶ {#views}

| 生成メソッド | 使う場面 |
|---|---|
| [`Create`](../api/winforms-structuregrid/#member-create) | 行直下にグループがない一覧を、下書きの格納順に表示する |
| [`CreateView`](../api/winforms-structuregrid/#member-createview) | 一部の行を抽出する、並べ替える、行をグループ分けする。要約列がなければ `[]` を渡す |
| [`CreateWithGroups`](../api/winforms-structuregrid/#member-createwithgroups) | 格納順のまま行直下の各グループをボタン列にする。抽出と併用する場合は同じ列定義を `CreateView` に渡す |

二つ目の表として `filtered` を別のパネルに追加します。正の数量を降順に並べ、見出しが最初に現れた順に行をまとめます。格納順は変わりません。生成した列では標準の見出しによるソートは無効です。

{{code:winformsView}}

数量が 9 と 0 なら Bulk の Pen だけが表示されます。表示されない行のエラーもセッションに残ります。6 と 4 なら両方の行が表示されます。変更のたびに行を再評価し、ページ分割機能はありません。実際に使う行数で応答を確認してください。

### グループや子表を開く {#groups}

別の[住所の例]({{github}}/website/ui/Desktop/Addresses.cs)では、拠点の参照を許可し、コピーを禁止します。権限の指定には `Immutive.StructuralView.Editing` をインポートします。

{{code:desktopAddress}}

{{code:desktopSummary}}

{{code:winformsGroup}}

ボタンには **Tokyo** と表示されます。HQ はコピー禁止なので、渡された `text` 関数は `null` を返します。行直下のグループごとに列を指定してください。指定がなければ生成時に `NotSupportedException` が発生することがあります。

ボタンをクリックするか、グループセルを選んで Enter を押すか、[`forms.OpenCurrentGroup()`](../api/winforms-structuregrid/#member-opencurrentgroup) を呼びます。別フォームのエディターは表が管理します。タイトルには開いてからの変更件数が出ます。閉じても共有中の下書きは残ります。通常のセルではこのメソッドは `null` を返します。

入れ子の一覧は親セルの中で子表として開けます。親の行を特定できるように、生成時には外側の繰り返しを指定します。セルをクリックするか Enter で開き、入力を終えた後に Esc で戻ります。子表には独立した選択範囲があり、親の権限を引き継ぎます。

## コントロールを破棄する {#lifetime}

セッションは UI スレッド上で変更します。別スレッドでの処理結果を反映するには `Control.InvokeAsync` を使います。WinForms のフォームを破棄すると、子コントロールも破棄され、購読が解除されます。部品を個別に取り外して交換する場合は、古い部品の `Dispose()` を呼びます。アプリが追加したイベント購読も解除してください。

この例はメモリ上で編集します。入力中のセルを確定し、権限を確認して[候補を保存する](../editing/#commit)処理はアプリ側で用意します。[UI パッケージの比較](../ui/)や[両方の Windows UI を一つのアプリで使う例]({{github}}/examples/DesktopPlayground/Program.cs)も参照してください。
