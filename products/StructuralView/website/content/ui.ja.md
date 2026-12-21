# UI を選ぶ

オブジェクト全体を編集するなら**フォーム**、行の見比べや範囲の貼り付けには**表**を使います。同じ編集セッションにつなぐと、フォームで直した値が表にも反映されます。下書き、検証結果、有効にした取り消し履歴を共有できます。

## 作りたい画面から選ぶ {#screens}

| 作りたい画面 | 最初に試す例 |
|---|---|
<!-- blazor -->
| 一覧も編集できる対話型 Web フォーム | [Blazor](../blazor/) · 配置の違う 2 画面で下書きを共有 |
<!-- /blazor -->
<!-- wpf -->
| WPF のフォームと DataGrid | [WPF](../wpf/) · 行を絞り込み、住所を 1 列に要約 |
<!-- /wpf -->
<!-- winforms -->
| Windows フォームにエディターと DataGridView を配置 | [WinForms](../winforms/) · 数量 2 件を貼り付けてカートをリセット |
<!-- /winforms -->
| 既存の入力部品と画面遷移を維持 | [Editing](../editing/#integrate) · 入力、通知、エラーへの移動、購読の解除を自分で実装 |
| 読み取り専用の表やツリー | [Core](../display/#tables) · 下書きを作らずに値を出力 |

[UI の参照を追加する](../guide/#packages)のは画面のプロジェクトです。[モデルを別プロジェクトに置く](../overview/#projects)と UI への依存を避けられます。

## UI ごとの違い {#platforms}

| UI | 配置と表 | クリップボードと後始末 |
|---|---|---|
<!-- blazor -->
| [Blazor](../blazor/#layout) | Razor テンプレート、ページ分割あり。子表はタブかセル内 | ブラウザーの許可が必要。メニューはアプリで用意。コンポーネントは Blazor が破棄 |
<!-- /blazor -->
<!-- wpf -->
| [WPF](../wpf/#views) | 標準コントロール、子表はセル内。ページ分割なし | OS と `ContextMenu` を使用。ウィンドウを閉じたら UI スレッドで両方の部品を破棄 |
<!-- /wpf -->
<!-- winforms -->
| [WinForms](../winforms/#views) | 標準コントロール、子表はセル内。ページ分割なし | OS と `ContextMenuStrip` を使用。親フォームの破棄で子も破棄。取り外した部品は自分で破棄 |
<!-- /winforms -->

<!-- winforms -->
[Windows Playground]({{github}}/examples/DesktopPlayground/Program.cs) の左下で、注文を **Price** の降順にします。左の **Quantity** に上から 3、4 の 2 行を貼り付けます。右の表は格納順のまま **ID 7 が 4、ID 8 が 3** になり、合計は 100 です。表示順を変えずに 2、1 を貼ると合計は 50 に戻ります。[貼り付けの検査]({{github}}/examples/DesktopPlayground/OrderTransfer.cs)では、列の移動後も同じ行を更新し、2 行目が編集禁止なら 1 行目も変更しないことを確認します。
<!-- /winforms -->

## 画面間で何を共有するか {#shared}

- **下書き**　独立して編集するならセッションを分けます。[確定](../editing/#commit)の前に各画面で入力を終え、[変換できない文字列](../editing/#input)と検証エラーを確認します。
- **一覧**　絞り込み、並べ替え、行のグループ分けでは格納順は変わりません。抽出対象外の行のエラーも保存を妨げます。グループ列は 1 行の複数項目をセルにまとめ、詳細を開くために使います。
- **保存**　[競合の解決](../editing/#external)とデータベースへの書き込みはアプリが担当します。失敗時は下書きを残します。

## 読み取りを許可し、コピーを禁止する {#access}

`ReadOnly` はフォーカスでき、既定ではコピーも可能です。フォーカスを許してコピーを禁止するなら `new EditAccess(EditMode.ReadOnly, AllowCopy: false)` を使います。フォーカスも禁止するなら `Disabled`、非表示にするなら `Hidden` です。

[操作の制限](../editing/#permissions)は各画面に適用し、サーバーでも権限を確認します。フィルターだけでは解除すると行が見えます。
