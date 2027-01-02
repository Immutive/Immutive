# Immutive.StructuralView.WinForms

[English](README.md)

Windows Forms の同じ画面で、モデルとその明細をまとめて編集できます。

Windows の .NET 10 以降で、生成した編集セッションを `StructureEditor.Create(session)` に渡します。UI スレッドで変更し、利用後にコントロールを破棄してください。保存と認可はアプリ側で行います。

表には `StructureGrid.Create(session, repeat)` を使います。子表を含むセルをクリックするか Enter キーを押すと、その場で明細を編集できます。下書きは共通で、選択範囲は表ごとに独立しています。コピーと貼り付けには親子両方の許可が必要です。セルの入力を終えてから Esc キーまたは「閉じる」で親のセルに戻ります。

[1.3.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView.WinForms-1.3.0)
