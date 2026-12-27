# Immutive.StructuralView.Editing

[English](README.md)

元のモデルを変えずに下書きを編集できます。保存に成功すると、新しい不変モデルが得られます。

モデル側で `Immutive.StructuralView.Editing` を参照すると、本体、生成器、検証機能も導入されます。`[GenerateStructureSchema]` と `[GenerateStructureEdits]` を併記し、`Model.StructureSchema.BeginEdit(original)` で編集を始めます。`Changed` を購読し、生成された `Fields` で項目を編集します。同じセッションへの書き込みは順に行います。

生成されたエディターでは、宣言した検証規則が既定で有効です。`ValidateWith` で独自の規則を追加できます。下書きの検証を無効にするには `BeginEdit(original, validation: false)` を使います。確定前に `HasInvalidInput` と `Problems` を確認します。カスタム属性は候補の構築後に評価します。

`ValidateWith` では `field.TryGetInputValue(out var value)` で読み、変換できなければその入力を使う規則だけを保留します。`Value` には直前の変換成功値が残ります。許可された null、0、範囲外の数値も変換は成功です。下書きを破棄する前に、型付き変更と未変換文字列の有無を `HasPendingChanges` で調べ、`IsSaving` と `ExternalUpdate` は別に確認します。

キー付き行は `edit.Fields.Items.ByKey("A")`、スカラーの一覧は `edit.Fields.Values.ByIndex(1)` で選びます。位置は下書きの格納順で 0 から数えます。

親と複数の行をまとめて変更するときは `Batch` を使います。例外が起きると直前の下書きに戻ります。外部条件が変わったら `Refresh()` を呼んでください。非同期検査を設定している場合は、変更を取り消した後も保存前に `ValidateAsync()` で再検査します。

`[GenerateInvariantFactory]` を指定すると、生成エディターは `Create` で再構築します。下書きの検証を無効にした場合も警告を承認した場合も、不変条件は必須です。構築できない場合は `TryBuild` が返す `InvariantException` を確認します。
