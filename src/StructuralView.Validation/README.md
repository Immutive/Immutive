# Immutive.StructuralView.Validation

Reference Immutive.StructuralView.Validation in the model project to get Core and the generator. Validate an immutable snapshot with schema.Validate(model). Use DataAnnotations for individual values and StructureRule on static bool methods for related fields. The schema must expose the public members it validates. Metadata lookup uses reflection even with generated rule calls. Keep member metadata when trimming.

モデル側で Immutive.StructuralView.Validation を参照すると本体と生成器も導入されます。schema.Validate(model) で不変モデルを検証します。単項目には DataAnnotations、項目間には static bool メソッドの StructureRule を使います。対象の公開メンバーをスキーマに含めてください。ルール呼び出しを生成する場合もメタデータの取得には Reflection を使います。トリミング時はメンバー情報を保持してください。

Immutive.Invariants is included. Use `[GenerateInvariantFactory]` and `[Invariant]` for conditions that must hold before construction. Validation maps these rules to schema paths and translated messages. Use `[StructureRule]` for additional validation such as warnings.

Immutive.Invariants も導入されます。生成前に必須の条件は `[GenerateInvariantFactory]` と `[Invariant]` で定義します。Validation は同じ規則をスキーマ上のパスと翻訳に対応付けます。警告などの追加検証には `[StructureRule]` を使います。

In the same .resx, define `Range` once as `{0} must be between {1} and {2}.` Override it for a model with `Window_Range` or for one field with `Window_Start_Range`. Both packages try the field, model and shared keys in each language before consulting the parent language. Call `issue.GetMessage(culture)` to display the result.

同じ .resx の `Range` に `{0}は{1}～{2}です。` と書き、モデル別には `Window_Range`、項目別には `Window_Start_Range` で上書きします。両パッケージとも各言語で項目、モデル、共通の順に探してから親言語に進みます。`issue.GetMessage(culture)` で表示します。
