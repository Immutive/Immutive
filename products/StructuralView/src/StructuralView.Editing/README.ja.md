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

## 開発版で前回からの編集項目を調べる

出荷の下書きで送料だけが変わったとき、明細の数量だけから求めた表示用の合計をそのまま使えます。前回の計算に対応する下書きで目印を取得します。

```csharp
var before = edit.CaptureCheckpoint();
var fee = edit.Fields.Fee;
fee.Set(6m);
bool onlyFee = edit.GetSingleChangedFieldId(before) == fee.Id;
```

送料が 5 から 6 に変わると `onlyFee` は `true` です。表では列の ID を返し、行は区別しません。実際の編集が 0 回、複数回、入力の変換失敗、行操作、一括編集（取消を含む）、履歴の復元、`Refresh()`、保存開始、別の下書きでは `null` です。通常の計算に戻してください。

生成エディターと同様、手書きのバインドでもスロットと項目 ID を一対一に対応させます。取得できるのは下書きの編集箇所です。ファクトリが構築した値では別の項目も変わることがあります。目印はモデルや編集履歴を保持しません。検証結果や外部データの有効性は保証しません。保存の判断には通常の検証を使い、外部条件の変更時には `Refresh()` を呼びます。

## 開発版で元の行位置を再利用する

利用側は引き続き `edit.Fields.Items.ByKey(7)` を呼びます。Core と Editing を対応する開発版にそろえ、C# 14 でビルドすると、生成器が対象の表に自動で `EditScope.IndexedRows` を選びます。Immutive.Optimize の導入も Immutive.Immutability の `[Immutable]` 属性も不要です。配布済みの StructuralView 1.1.0 では通常の検索を使います。

生成器は、再帰しないルートモデル直下の `ImmutableArray<T>` について、行の型とキーを確認します。元のスナップショットは変更しないでください。行はモデルと同じアセンブリに宣言し、基底レコードや `partial` を使わない位置指定の `sealed record class` にします。キーは `[property: StructureSchemaKey]` を付けた位置指定の `int` で、コンパイラーが生成した getter を使います。ほかの一覧には `EditScope.Rows` を使います。

元の表が16～8,192行の場合、初回の検索でキーを走査します。キーが一定の間隔で増加または減少していれば、次回から先頭のキーと間隔を基に行位置を計算し、位置配列を確保しません。それ以外では、次の検索で最大32 KiBの位置データを持つ `short[]` を作る場合があります。不規則なキーで幅（最大値 − 最小値 + 1）が16,384または行数の8倍を超える場合は通常の検索を使います。ホットリロードが利用できる環境では、どのキーでも通常の検索を使います。

下書きごとに保持するのは直近の1表分です。元の配列とキー取得関数がどちらも同じ場合に行位置を再利用します。準備は O(n)、その後の元行の検索は O(1) です。追加行は毎回走査し、削除、保留中の入力、検証は従来どおり確認します。検索回数が少ない場合や表を頻繁に切り替える場合は、かえって遅くなることがあります。

モデルのプロジェクトで `dotnet build -c Release --no-incremental -p:EmitCompilerGeneratedFiles=true` を実行し、今回生成した `obj` 配下の `*.Editing.g.cs` を確認します。`scope.IndexedRows` は再利用の候補、`scope.Rows` は通常の検索です。

対象から外すには、ルートスキーマの宣言ファイルに対応する `.editorconfig` の節に `immutive_optimize = off` を指定し、再ビルドします。この設定は Optimize がなくても使えます。除外後も、同じ表オブジェクトを繰り返し使うときの従来の辞書は利用されます。

モデルのプロジェクトが Immutive.Optimize のローカルβ版を参照している場合は、`dotnet build -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true` を実行すると、`obj` 配下の `*.Editing.g.cs` にある `// Optimize` のコメントで選択理由を確認できます。`-p:ImmutiveOptimize=off` を指定すると、プロジェクト全体でこの行位置の共有を無効にできます。
