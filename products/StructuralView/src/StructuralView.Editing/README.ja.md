# Immutive.StructuralView.Editing

[English](README.md)

元のモデルを変えずに下書きを編集できます。保存に成功すると、新しい不変モデルが得られます。

モデル側で `Immutive.StructuralView.Editing` を参照すると、本体、生成器、検証機能も導入されます。`[GenerateStructureSchema]` と `[GenerateStructureEdits]` を併記し、`Model.StructureSchema.BeginEdit(original)` で編集を始めます。`Changed` を購読し、生成された `Fields` で項目を編集します。同じセッションへの書き込みは順に行います。

生成されたエディターでは、宣言した検証規則が既定で有効です。`ValidateWith` で独自の規則を追加できます。下書きの検証を無効にするには `BeginEdit(original, validation: false)` を使います。確定前に `HasInvalidInput` と `Problems` を確認します。カスタム属性は候補の構築後に評価します。

`ValidateWith` では `field.TryGetInputValue(out var value)` で読み、変換できなければその入力を使う規則だけを保留します。`Value` には直前の変換成功値が残ります。許可された null、0、範囲外の数値も変換は成功です。下書きを破棄する前に、型付き変更と未変換文字列の有無を `HasPendingChanges` で調べ、`IsSaving` と `ExternalUpdate` は別に確認します。

上限超過を上限欄と複数の行に示すには `EditTargets.Rows(tablePath, keys, "Slots", related: limitPath)`、経路が一つなら `EditTargets.At(path)` を使います。`ValidateWith` で対象のキーを毎回求め、`targets.Problems(fields, code, message)` を返します。違反はセルに対応付ける前に 1 件と数えます。本文にはどの表示先でも開示できる情報だけを含めます。更新時は同じ版の生成器でモデルのプロジェクトを再ビルドします。項目を特定できない場合は本文を伏せた診断 1 件になります。

キー付き行は `edit.Fields.Items.ByKey("A")`、スカラーの一覧は `edit.Fields.Values.ByIndex(1)` で選びます。位置は下書きの格納順で 0 から数えます。

親と複数の行をまとめて変更するときは `Batch` を使います。例外が起きると直前の下書きに戻ります。外部条件が変わったら `Refresh()` を呼んでください。非同期検査を設定している場合は、変更を取り消した後も保存前に `ValidateAsync()` で再検査します。

`[GenerateInvariantFactory]` を指定すると、生成エディターは `Create` で再構築します。下書きの検証を無効にした場合も警告を承認した場合も、不変条件は必須です。構築できない場合は `TryBuild` が返す `InvariantException` を確認します。

[1.1.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView.Editing-1.1.0)

## 開発版で元の行位置を再利用する場合

Editing は単独で使えます。次の連携は開発版限定で、利用は任意です。モデルのプロジェクト（.NET 10、C# 14）からローカルの `Immutive.Optimize` 0.2.0-beta.2 パッケージを直接参照します。利用側は引き続き `edit.Fields.Items.ByKey(7)` を呼びます。

生成器が `EditScope.IndexedRows` を選べるのは、ルートモデル直下の `ImmutableArray<T>` です。モデルと行を同じプロジェクトに宣言し、両方に Immutive.Immutability の `[Immutable]` を付けます。行は `partial` や基底レコードを使わない位置指定の `sealed record class` で、キーは `[property: StructureSchemaKey]` を付けた位置指定の `int` の自動プロパティに限ります。ほかの一覧には `EditScope.Rows` を使います。

同じ下書きで繰り返し検索すると、一度に1表の元の行位置を再利用できる場合があります。未確定の編集と行の追加・削除は別に確認します。現在の対象は16～8,192行で、キーがまばらな場合や実行環境でホットリロードが利用できる場合は見送ります。索引にはメモリが必要で、検索回数が少ない場合や表を頻繁に切り替える場合は構築の負担でかえって遅くなることがあります。

モデルのプロジェクトで `dotnet build -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true` を実行します。`obj` 配下の `*.Editing.g.cs` で `// Optimize` のコメントと呼び出し先を確認します。`IndexedRows` は再利用の候補、`Rows` は通常の経路です。除外するときはルートモデルの宣言ファイルに対応する `.editorconfig` の節に `immutive_optimize = off` を指定し、再ビルドします。
