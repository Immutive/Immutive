# WinForms でフォームと表を作る

`Immutive.StructuralView.WinForms` は、カート全体の `UserControl` と明細の `DataGridView` を生成し、入力を同期します。既存の部品を使い続けるなら [Editing に直接つなげます](../editing/#integrate)。

## 一度の入力をフォームと表で確認する {#screen}

[カートのモデルで編集コードを生成](#start)し、両方の部品に同じセッションを渡します。表には表示する一覧も指定します。

{{code:winformsBind}}

フォームで Pen の数量を **3 → 9**、Paper を **5 → 0** に変えます。どちらの部品にも新しい数量と Paper の範囲エラーが表示されます。原本の数量は 3 と 5 のままです。

![Windows Forms のフォームと DataGridView。Pen は 9、Paper は 0 で赤いエラーアイコンが付き、両方に保存値へ戻すボタンがある。]({{base}}assets/winforms.png)

Paper の **Restore（保存値に戻す）** を押すと、両方で 5 に戻り、エラーが消えます。Pen は 9 のままです。

Windows で[この版のソース]({{repozip}})を展開し、`global.json` の SDK と .NET 10 デスクトップ ランタイムを用意します。ルートで実行してください。

```sh
dotnet run --project website/ui/Desktop -- --winforms
```

修正前に `session.Problems` の 1 件を [`grid.TryReveal(issue)`](../api/winforms-structuregrid/#member-tryreveal) に渡すと該当箇所が開きます。抽出対象外ならフォームで [`editor.TryReveal(issue)`](../api/winforms-structureeditor/#member-tryreveal) を試します。グリッドや入力欄が無効なら `false` を返します。修正済み・非表示の項目でも `false` になることがあります。フォームでは表示幅に余裕があれば、入力欄と一緒に項目名と状態記号も見える位置までスクロールします。全体のエラーや移動先のない診断は権限に応じて要約します。

## カートを定義して部品を配置する {#start}

`net10.0-windows` で `UseWindowsForms` を有効にし、`Immutive.StructuralView.WinForms` を参照します。両方の Windows UI が必要なのは実行例だけです。モデルを別プロジェクトに置く場合は、そこで Editing と Core の生成器を[同じ版で使います](../guide/#packages)。

{{code:desktopModel}}

[WinFormsDemo.cs]({{github}}/website/ui/Desktop/WinFormsDemo.cs) と同様に `Immutive.StructuralView.WinForms` をインポートします。[部品の生成](#screen)に続けて、表を下端に固定し、残りの領域にフォームを置きます。

{{code:winformsPanel}}

起動時に同じ `using` の範囲内で `Application.Run(window)` を呼びます。既存のフォームならパネルの `Controls` に上と同じ順で追加します。

## 入力欄とメッセージを調整する {#layout}

フォームはスクロールできる `FlowLayoutPanel` にグループとキー付きの行を縦に並べます。null を許さない `bool` の `Express` はチェックボックス、`Quantity` はテキスト欄です。キー、計算項目、入力変換に対応しない型は読み取り専用です。表の単一値はテキストセルに表示します。

| 入力 | 確認すること |
|---|---|
| `x` | `session.HasInvalidInput` が true になり、訂正用に文字列が残る |
| `0` | 変換は成功。範囲エラーは `session.Problems` と入力欄の `AccessibleDescription`、セルの `ErrorText` と `ToolTipText` に出る |

- **独自の部品**　項目ごとのテンプレートは指定できません。`access` で生成欄を隠し、`NumericUpDown` を同じ下書きにつなぎます。`session.Fields.Items.ByKey(1).Quantity.Set(6)` で入力を反映し、`session.Changed` で部品を更新します。
- **権限**　各画面の `access` で[編集とコピーを制限](../ui/#access)します。親の制限も有効です。外部で条件を変えたら `session.Refresh()` を呼びます。
- **言語**　変換は `culture`、UI の文言は `language`、`EditorLabels.Paste` などの上書きは `labels` です。例の範囲エラーは英語で固定しています。翻訳には[検証のリソース](../validation/#messages)を使います。

## ホストの配色を使う {#theme}

[フォームと表](#screen)に同じ配色を指定します。Pen の数量を 9、Paper を 0 に変更したまま実行すると、通常の背景は薄い青、変更は青緑、エラーはピンクになります。入力内容や検証結果は変わりません。

{{code:winformsTheme}}

- **通常のセル**　`DefaultCellStyle` と行、列、セルのスタイルを標準の優先順で継承します。表の `Font` と選択色は標準の設定を使います。生成フォームには `BackColor`、`ForeColor`、`Font` を指定できます。
- **強調の優先順**　[`EditorColors`](../api/winforms-editorcolors/) は変更、警告、エラーの順に指定します。既定は LemonChiffon、PeachPuff、MistyRose です。重なるとエラー、警告、変更の順に一つの背景を使います。`Color.Empty` なら継承色を保ちます。ハイコントラストでは状態色を省きます。元値や診断はラベルとツールチップにも残ります。
- **適用範囲**　`grid.StateColors` は子表と別フォームの詳細にも届きます。表は各セルの `InheritedStyle` を保ち、表示時にだけ状態色を重ねます。さらに調整する場合は `CellFormatting` で `e.CellStyle` を編集します。標準メニューには表の基本色とフォントを使います。

[Windows Playground]({{github}}/examples/DesktopPlayground/Appearance.cs) のタイトルで DPI と Windows のコントラスト設定を確認します。Price に `1e-` を入力し、System、Dark、Custom と **Text 150%** を切り替えます。Tab で入力欄に戻り、フォーカスが見え、ナレーターで項目名と入力エラーを確認できるか試してください。Windows の表示倍率やコントラストテーマを変えた場合は、アプリを再起動して同じ操作を試します。独自のメニュー、第三者テーマやセルの描画を使う場合は、文字色とのコントラスト、選択、フォーカス、読み上げを確認します。

## 行を絞り込む、グループ列を作る {#views}

| 表示したいもの | StructureGrid のメソッド |
|---|---|
| 格納順でグループ列なし | [`Create`](../api/winforms-structuregrid/#member-create) |
| 格納順で住所を 1 セルに要約 | [`CreateWithGroups`](../api/winforms-structuregrid/#member-createwithgroups) に行直下の各グループの要約列を渡す |
| 行を抽出、並べ替え、グループ分け | [`CreateView`](../api/winforms-structuregrid/#member-createview) に `RowView` を渡す。グループ列なしなら `[]`、[住所もまとめるなら `[column]`](#groups) |

別のパネルに `filtered` を追加します。正の数量を降順に並べ、見出しが最初に現れた順にまとめます。

{{code:winformsView}}

| 下書きの格納順 | 絞り込んだ表 | Paper のエラー |
|---|---|---|
| Pen 9、Paper 0 | Bulk に Pen | セッションに残る |
| [6 と 4 を貼り付ける](#clipboard) | Bulk に Pen、Standard に Paper | 解消 |

格納順は変わりません。大量の行を扱う場合は `RowView` で表示対象を絞り、関連する書き込みを [`session.Batch`](../editing/#history) でまとめて、各表の更新を 1 回にします。1 セルの変更でも全行を再評価することがあります。ページ分割はありません。[Windows の計測例]({{github}}/examples/DesktopPlayground/MeasureDesktop.cs)は 50 行と 1 万行で、1 セルの変更、50 セルの一括変更、テーマ切り替えを比較します。表示するのは両 UI 合計の経過時間と UI スレッドの割り当てです。

`CreateView` に渡す [RowView](../editing/#grid) は集計にも使えます。並べ替え可能な列の見出しをクリック、タップ、または UI Automation の `Invoke` で操作すると、昇順、降順、解除の順に切り替わります。Shift を押しながらクリックすると条件を追加できます。右クリックまたは Alt＋↓ で列メニューを開きます。

- 見出しが切れる場合は、メニューの **並べ替えを解除** に表示される順序を確認します。`↓1 降順` は第1キー、`↑2 昇順` は第2キーです。
- 数値列に `>=6` を適用してから `bad` を試します。前の条件を維持したまま、メニュー内にエラーが表示されます。選択された文字列を書き換え、Enter で再試行できます。
- 列をグループに追加すると行見出しから折りたためます。グループを要約する列は次節で指定します。

同じデータを別単位で入力するには、フォームと表の生成時に [`conversions: units`](../editing/#units) を渡します。[Windows 実行例]({{github}}/examples/DesktopPlayground/UnitViews.cs)で 2.25 秒を 2,250 ミリ秒に戻し、貼り付けの失敗と取消も確認できます。

### 行の絞り込みと住所の要約列を組み合わせる {#groups}

[住所の例]({{github}}/website/ui/Desktop/Addresses.cs)では、住所を要約する列を `session.GroupColumn` で作ります。格納順なら `CreateWithGroups`、`Orders.Rows` を絞るなら同じ列と `RowView` を `CreateView` に渡します。

<details><summary>注文のモデル、要約列、コピー制限の定義を見る</summary>
{{code:desktopAddress}}
{{code:desktopSummary}}
</details>

格納順なら **Tokyo と Kyoto** が並びます。

{{code:winformsGroup}}

絞り込むと **Kyoto の注文だけ**が残ります。

{{code:desktopCity}}

{{code:winformsCity}}

`Policy` には `Immutive.StructuralView.Editing` をインポートします。詳細で拠点を読めますが、コピーは禁止です。渡された `text` 関数は HQ と Branch に `null` を返すので、要約には市区だけが出ます。

入力列は列メニューで非表示にし、隣の列のメニューから再表示できます。列の移動と表示切り替えを禁止するには `AllowUserToOrderColumns` を `false` にします。幅と並び順は画面ごとに保持され、転記には表示中の列の順序を使います。絞り込みで 0 件になったら Alt＋↓ で条件を解除できます。

市区で並べ替えるには `CreateView` に `RowView` と空の列指定 `[]` を渡します。各列の上段に住所、下段に市区や拠点を表示します。標準コントロールは列ごとに見出しを持つため、親の見出しも各列に表示します。`HeaderText` に文字列を設定すれば、見出しを 1 行にしたり、任意の名前に替えたりできます。[列の操作例]({{github}}/examples/DesktopPlayground/GridHeaders.cs)では市区で並べ替え、先頭の注文だけを修正します。`RowView` を使わずに住所の要約列を省くと `NotSupportedException` が発生します。

セルのクリック、Enter、または [`forms.OpenCurrentGroup()`](../api/winforms-structuregrid/#member-opencurrentgroup) で別フォームの詳細を開きます。返されたエディターは表が管理します。開いてからの変更件数が表示され、閉じても下書きは残ります。通常のセルでは `null` が返ります。

入れ子の一覧では外側の表を作り、Enter で**親セルの中**に子表を開きます。選択範囲は独立し、親の制限を引き継ぎます。入力を終えて Esc で戻ります。

抽出と住所の検査を実行するには、[起動コマンド](#screen)の `--winforms` を `--capture artifacts/screens` に変えます。

## 数量 2 件を貼り付け、メニューを拡張する {#clipboard}

最初の表でセルの入力を終え、Pen の Quantity を選びます。Ctrl+C と Ctrl+V は OS のクリップボードを使います。コードではクリップボードを経由せずに同じ操作を試せます。

| 呼び出し | 結果 |
|---|---|
| [`grid.CopySelection()`](../api/winforms-structuregrid/#member-copyselection) | 画面例では `"9"`。飛び飛びの選択やコピー禁止セルを含む場合は `null` |
| [`grid.PasteSelection("6\r\n4")`](../api/winforms-structuregrid/#member-pasteselection) | [`PasteResult`](../api/editing-pasteresult/) は `Applied`。両方に 6 と 4 が表示され、エラーが消える |

貼り付けは左上から一度だけ適用します。キーや要約列を含む場合、表をはみ出す場合、変換や検証に失敗した場合は全体が拒否されます。行や列の移動後は選び直します。

選択範囲の外を右クリックすると、そこが新しい起点です。`ContextMenuStrip` の Copy、Paste、SelectAll にカートを元に戻す操作を追加できます。

{{code:winformsMenu}}

## フォームを閉じるときに部品を破棄する {#lifetime}

生成、更新、破棄は UI スレッドで行います。別スレッドの処理結果は `Control.InvokeAsync` で反映します。

- **親フォームを破棄する場合**　子コントロールも破棄され、セッションの購読が解除されます。
- **部品を交換する場合**　取り外した部品の `Dispose()` を呼びます。
- **どちらの場合も**、アプリが追加したイベント購読は自分で解除します。

入力を終え、権限を確認して[候補を保存する](../editing/#commit)のはアプリ側です。[2 つの Windows UI での編集例]({{github}}/examples/DesktopPlayground/Program.cs)はメモリ上で下書きを共有します。
