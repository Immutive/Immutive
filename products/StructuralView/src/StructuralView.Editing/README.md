# Immutive.StructuralView.Editing

Reference Immutive.StructuralView.Editing in the model project. It brings in Core, the generator and Validation. Add [GenerateStructureEdits] alongside [GenerateStructureSchema]. Call Model.StructureSchema.BeginEdit(original), subscribe to Changed, and use the generated Fields. Each edit session has one serialized writer. Saving acknowledges a new immutable snapshot. Generated editors validate by default alongside ValidateWith callbacks. Use BeginEdit(original, validation: false) to opt out. Check HasInvalidInput and Problems before committing. Custom attributes run on the built candidate.

Select a keyed row with `edit.Fields.Items.ByKey("A")` or a scalar in a list with `edit.Fields.Values.ByIndex(1)`. Indices start at zero and follow the current storage order of the draft.

モデル側でImmutive.StructuralView.Editing を参照します。本体、生成器、検証機能も導入されます。GenerateStructureSchema と GenerateStructureEdits を併記し、Model.StructureSchema.BeginEdit(original) で編集を始めます。Changed を購読して生成された Fields を操作します。更新は直列化し、保存成功時に新しい不変モデルを返します。 生成版では宣言した検証規則が既定で有効です。ValidateWith の手動ルールも併用できます。検証を無効にする場合は BeginEdit(original, validation: false) を使います。確定前に HasInvalidInput と Problems を確認します。カスタム属性は候補の構築後に評価します。

キー付き行は `edit.Fields.Items.ByKey("A")`、スカラーの一覧は `edit.Fields.Values.ByIndex(1)` で選びます。位置は下書きの格納順で 0 から数えます。

With `[GenerateInvariantFactory]`, the generated editor rebuilds through `Create`. Disabling draft validation or confirming warnings cannot bypass the factory. Inspect the `InvariantException` returned by `TryBuild` if construction fails.

`[GenerateInvariantFactory]` を指定すると、生成エディターは `Create` で再構築します。下書きの検証を無効にした場合も警告を承認した場合も、不変条件は必須です。構築できない場合は `TryBuild` が返す `InvariantException` を確認します。
