# Immutive.StructuralView.WinForms

For .NET 10 or later on Windows. Use `StructureEditor.Create(session)` with a generated edit session. Update on the UI thread and dispose the control when finished. The host authorizes and saves the immutable candidate.

Use `StructureGrid.Create(session, repeat)` for a table. Click a nested table cell or press Enter to edit its rows in place. Each table has its own selection and shares the draft. Both the parent and child must allow clipboard operations. After finishing cell input, press Esc or choose Close to return to the parent.

Windows の .NET 10 以降に対応します。生成した編集セッションを `StructureEditor.Create(session)` に渡します。UI スレッドで変更し、利用後にコントロールを破棄してください。保存と認可はアプリ側で行います。

表には `StructureGrid.Create(session, repeat)` を使います。子表を含むセルをクリックするか Enter キーを押すと、その場で明細を編集できます。下書きは共通で、選択範囲は表ごとに独立しています。コピーと貼り付けには親子両方の許可が必要です。セルの入力を終えてから Esc キーまたは「閉じる」で親のセルに戻ります。
