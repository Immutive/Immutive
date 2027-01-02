# Immutive.StructuralView.Blazor

[English](README.md)

Blazor でモデルを編集し、保存を拒否されたときも下書きを残せます。

モデル側で `Immutive.StructuralView.Editing` を参照し、`[GenerateStructureSchema]` と `[GenerateStructureEdits]` を指定します。UI 側で `Immutive.StructuralView.Blazor` を参照し、`StructureEditor` に生成したセッション、または `Schema`・`Value`・`OnCommit` を渡します。保存成功時は承認済みの不変モデルを、拒否時は `null` を返します。

## 標準入力

上限欄に `new FieldStyle(Hint: "/ 64") { InputMode = "numeric" }` を指定すると、上限を添えて数値キーボードを要求できます。変換、エラーからの移動、支援技術への関連付けは標準入力が担います。SKU の商品名のように、変換済みの下書き値に応じた文言を添えるには `Supplement` を指定します。標準入力で、変換に失敗しておらず、編集とコピーを許可された項目で呼ばれます。`null` を返すと文言を省けます。入力部品の差し替えには `Template` を使います。

## 子表

`EditorLayout<T>` に `Tabs = false` を指定すると、親行のセル内で繰り返し項目を開けます。ボタンをタップするか Enter で開き、Tab で子表の項目を移動し、Esc で閉じます。ページとクリップボードの選択範囲は子表ごとに独立します。子のキーが同じでも親が違えば別の行です。操作には親と子の両方の許可が必要です。既定ではタブに分けて表示します。

キーのないリストには 0 から始まる格納位置を表示します。行を移動すると表示位置は変わりますが、編集対象は同じ行です。`ShowRow` に渡る行の識別子はその下書き内でだけ有効です。

保存ボタンを押して `OnCommit` が `null` を返すと、同じ下書きで引き続き操作できる子表が再び開きます。開いた子表の情報は保存成功時やセッションの切り替え時に破棄します。

行の移動や絞り込みの後も、変更確認やエラーから元の親行の項目へ移動できます。読み取り専用の項目にもフォーカスできます。無効な項目は変更確認に表示しますが、移動はできません。非表示の項目や削除した行にはセルへのリンクを表示しません。

[1.3.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView.Blazor-1.3.0)
