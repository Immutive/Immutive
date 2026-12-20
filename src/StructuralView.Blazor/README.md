# Immutive.StructuralView.Blazor

Reference Immutive.StructuralView.Editing in the model project and opt into GenerateStructureSchema and GenerateStructureEdits. Reference Immutive.StructuralView.Blazor in the UI. Pass a generated session to StructureEditor or use Schema, Value and OnCommit. Return the accepted immutable snapshot, or null to preserve the draft.

モデル側で Immutive.StructuralView.Editing を参照し、スキーマと編集の生成を指定します。UI 側で本パッケージを参照し、StructureEditor に既存のセッション、または Schema・Value・OnCommit を渡します。保存成功時は承認済みモデル、拒否時は null を返します。

## Child tables

Set `Tabs = false` on `EditorLayout<T>` to open a repeated child inside its parent row. Press Enter on the cell button or tap it. Tab moves through the child controls and Escape closes the table. Each child table has its own pages and clipboard range. A row key belongs to its parent, so the same key in a second table addresses a different row. Access policies apply at both levels. Tabs remain the default.

An unkeyed list displays zero-based storage indices. After a move the caption changes while the binding follows the same draft row. In `ShowRow`, use the supplied draft-local row identity only within this session.

## 子表

`EditorLayout<T>` に `Tabs = false` を指定すると、親行のセル内で繰り返し項目を開けます。ボタンをタップするか Enter で開き、Tab で子表の項目を移動し、Esc で閉じます。ページとクリップボードの選択範囲は子表ごとに独立します。子のキーが同じでも親が違えば別の行です。操作には親と子の両方の許可が必要です。既定ではタブに分けて表示します。

キーのないリストには 0 から始まる格納位置を表示します。行を移動すると表示位置は変わりますが、編集対象は同じ行です。`ShowRow` に渡る行の識別子はその下書き内でだけ有効です。
