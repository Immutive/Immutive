# WPF でフォームと表を作る

`Immutive.StructuralView.Wpf` は、[Editing](../editing/) のセッションから WPF の `UserControl` と `DataGrid` を作ります。オブジェクト全体を入力するならフォーム、行を見比べたり範囲を貼り付けたりするなら表を使います。両方に同じセッションを渡すと、入力、エラー、元の値を共有でき、画面ごとに書き換え可能なビューモデルを用意する手間が省けます。

## 一つの入力を二つの画面で確認する {#screen}

フォームで Pen の数量を **3 から 9** に、Paper の数量を **5 から 0** に変えます。下の WPF 画面は入力後の下書きです。元のカートの数量は 3 と 5 のままです。

![WPF のフォームと表。Pen は変更後の 9、Paper は 0 に感嘆符が付き、1 から 99 の入力を促すメッセージが出ている。]({{base}}assets/wpf.png)

Paper の横の **Restore（保存値に戻す）** を押すと、フォームと表の両方で 5 に戻り、エラーが消えます。Pen は 9 のままです。Windows で再現するには、[この版のソース]({{repozip}})を展開し、`global.json` の SDK と .NET 10 デスクトップ ランタイムを用意します。リポジトリのルートから[デスクトップの実行例]({{tree}}/website/ui/Desktop)を起動してください。

```sh
dotnet run --project website/ui/Desktop -- --wpf
```

`session.Problems` の範囲エラーを [`grid.TryReveal(issue)`](../api/wpf-structuregrid/#member-tryreveal) に渡すと、必要なら詳細も開きます。表の抽出対象外なら [`editor.TryReveal(issue)`](../api/wpf-structureeditor/#member-tryreveal) を試します。修正済み、非表示、無効の項目などでは `false` が返ります。移動先のない診断や全体のエラーには、閲覧権限を考慮した要約を用意します。

## ウィンドウにフォームと表を置く {#start}

`net10.0-windows` を対象に `UseWPF` を有効にし、UI プロジェクトから `Immutive.StructuralView.Wpf` を参照します。モデルを別プロジェクトに置く場合は、そこで Editing を参照し、Core の生成器を使います。上の実行例は比較のため両方の Windows UI を参照します。自分のアプリには[使用する UI だけを追加](../guide/#packages)できます。

{{code:desktopModel}}

[WpfDemo.cs]({{github}}/website/ui/Desktop/WpfDemo.cs) では `Immutive.StructuralView.Wpf` をインポートし、`using W = System.Windows.Controls;` と宣言します。[フォーム](../api/wpf-structureeditor/#member-create)はセッションの全項目をたどり、[表](../api/wpf-structuregrid/#member-create)は型付きで指定した繰り返しを行にします。

{{code:wpfBind}}

`using` の有効範囲内で `window.Content = panel` を設定し、`window.ShowDialog()` を呼びます。表を下端に固定し、残りの領域をフォームが使います。既存の XAML に組み込むなら、それぞれを `ContentControl` に入れ、ウィンドウを閉じるまで保持します。

## 配置、入力部品、メッセージを調整する {#layout}

- フォームはグループと行の見出しを付けて項目を縦に並べ、スクロールできます。null を許さない `bool` の `Express` はチェックボックス、`Quantity` はテキスト欄です。行キー `Id`、計算項目、入力変換に対応しない型は読み取り専用です。
- 一項目を選択式にする場合、`access` で自動生成の欄を隠し、[独自の WPF 部品を同じ下書きにつなぎます](../editing/#permissions)。例として、選んだ数量を `session.Fields.Items.ByKey(1).Quantity.Set(6)` で反映し、`session.Changed` で部品を更新します。生成時に項目ごとのテンプレートを渡す機能はありません。
- [`EditAccess`](../api/editing-editaccess/) で `ReadOnly`、`Disabled`、`Hidden` を使い分けます。コピー禁止には `AllowCopy: false` も指定します。各画面に必要な制限を設定し、外部で条件を変えたら `session.Refresh()` を呼びます。親の制限も適用されます。
- 入力の変換は `culture`、UI の言語は `language`、`EditorLabels.Copy` などの文言の上書きは `labels` で指定します。範囲エラーはこのモデルで英語に固定しています。翻訳するには[検証のリソース](../validation/#messages)を使います。

範囲外の数値は検証エラーになります。`x` のように変換できない入力は訂正用に保持され、`session.HasInvalidInput` が true になります。`session.Problems` と併せて確認してください。WPF では自動化用のヘルプテキストやセルのツールチップにも診断が反映されます。

## 表示する行を選ぶ、詳細を開く {#views}

| 目的 | 生成メソッド | 結果 |
|---|---|---|
| 通常の行を表示 | [`Create`](../api/wpf-structuregrid/#member-create) | 下書きの格納順に並ぶ |
| 複数項目のグループを一つのセルに表示 | [`CreateWithGroups`](../api/wpf-structuregrid/#member-createwithgroups) | 行直下のグループごとに指定した要約列ができる |
| 行を抽出、整列、グループ分け | [`CreateView`](../api/wpf-structuregrid/#member-createview) | 行の条件と要約列を一緒に指定できる。要約列がなければ `[]` |

正の数量だけを別の表に出すには、次の `filtered` を別の表示領域に置きます。WPF の列見出しによるソートは無効です。次の条件で並べ替えた後、最初に現れた見出しの順に行をまとめます。下書きの格納順は変わりません。

{{code:wpfView}}

9 と 0 のときに見えるのは Bulk の Pen だけです。Paper のエラーはセッションに残ります。[6 と 4 を貼り付ける](#clipboard)と、両方の行が表示されます。変更後は条件が再評価されます。Windows の表は全体を処理し、ページ分割機能はありません。大量のデータを扱う場合は UI スレッドでの処理時間を確認してください。

### 住所を一つの列にまとめる {#groups}

別の[住所の例]({{github}}/website/ui/Desktop/Addresses.cs)では、詳細で拠点を読めますが、コピーを許可するのは市区だけです。権限の指定には `Immutive.StructuralView.Editing` をインポートします。

{{code:desktopAddress}}

{{code:desktopSummary}}

{{code:wpfGroup}}

セルの要約は **Tokyo** です。HQ はコピー禁止なので、要約関数には `null` が渡ります。制限を守るため、渡された `text` 関数から値を取得します。このモデルで要約列の指定を省くと `NotSupportedException` が発生します。

セルを選んで Enter、クリック、または [`wpf.OpenCurrentGroup()`](../api/wpf-structuregrid/#member-opencurrentgroup) で別ウィンドウの詳細を開きます。返されたエディターは表が管理します。通常のセルでは `null` が返ります。詳細には開いてからの変更件数が出ます。閉じても共有中の下書きは残ります。

繰り返しが入れ子の場合は、**親セルの中**に子表を開きます。親の行を特定できるように、生成時には外側の繰り返しを指定します。Enter で開き、セルの入力を終えてから Esc で親に戻ります。表ごとに選択範囲を持ちます。

## コピー、貼り付け、メニューの追加 {#clipboard}

セルの入力を終え、先頭行の Quantity を選びます。上の画面で [`grid.CopySelection()`](../api/wpf-structuregrid/#member-copyselection) は `"9"` を返します。選択が飛び飛びだったり、コピーできない項目があったりすると `null` です。[`grid.PasteSelection("6\r\n4")`](../api/wpf-structuregrid/#member-pasteselection) は左上から 2 行分を一度だけ反映し、`Applied` を返します。キーや要約列を含む場合、表をはみ出す場合、検証に失敗する場合は全体が拒否されます。[`PasteResult`](../api/editing-pasteresult/) を確認してから結果を表示します。

Ctrl+C と Ctrl+V はシステムのクリップボードを使います。選択範囲外を右クリックすると、そこが新しい選択の起点になります。WPF の `ContextMenu` にある Copy、Paste、SelectAll に、下書き全体を戻す操作を追加できます。

{{code:wpfMenu}}

## ウィンドウを閉じるまで購読を保つ {#lifetime}

生成、変更、破棄を同じ UI スレッドで行い、バックグラウンドからの更新には `Dispatcher.InvokeAsync` を使います。モードレスの場合は `Closed` で自分のイベント購読を解除し、[`editor.Dispose()`](../api/wpf-structureeditor/#member-dispose) と [`grid.Dispose()`](../api/wpf-structuregrid/#member-dispose) を呼びます。`Show()` の直後に `using` の範囲を抜けると、表示中に購読が外れてしまいます。

この例はメモリ上で編集します。入力を終えて権限を確認し、[Editing で候補を保存する](../editing/#commit)処理はアプリ側で用意します。[UI パッケージの比較](../ui/)と[両方の Windows UI を同時に表示する例]({{github}}/examples/DesktopPlayground/Program.cs)も参照してください。
