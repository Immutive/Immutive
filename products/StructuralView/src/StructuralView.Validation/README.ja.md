# Immutive.StructuralView.Validation

[English](README.md)

モデル側で Immutive.StructuralView.Validation を参照すると本体と生成器も導入されます。schema.Validate(model) で不変モデルを検証します。単項目には DataAnnotations、項目間には static bool メソッドの StructureRule を使います。対象の公開メンバーをスキーマに含めてください。ルール呼び出しを生成する場合もメタデータの取得には Reflection を使います。トリミング時はメンバー情報を保持してください。

Immutive.Invariants も導入されます。生成前に必須の条件は `[GenerateInvariantFactory]` と `[Invariant]` で定義します。Validation は同じ規則をスキーマ上のパスと翻訳に対応付けます。警告などの追加検証には `[StructureRule]` を使います。

既定の .resx で項目、モデル、共通の順に最初の空白でない文言のキーを選びます。翻訳は同じキーで登録します。未訳なら ResourceManager が同じキーで親言語、既定言語を検索します。`issue.GetMessage(culture)` で表示します。
