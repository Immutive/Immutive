# Immutive.StructuralView.Validation

[English](README.md)

不変モデルの値の誤りや、項目間の矛盾を見つけられます。

モデル側で `Immutive.StructuralView.Validation` を参照すると本体と生成器も導入されます。`schema.Validate(model)` でモデルを検証します。個々の値には DataAnnotations を使い、項目間の条件は `static bool` メソッドに `[StructureRule]` を付けて定義します。

検証対象の公開メンバーをスキーマに含めてください。ルール呼び出しを生成する場合もメタデータの取得にはリフレクションを使います。トリミング時はメンバー情報を保持してください。

Immutive.Invariants も導入されます。生成前に必須の条件は `[GenerateInvariantFactory]` と `[Invariant]` で定義します。Validation は同じ規則をスキーマ上のパスと翻訳に対応付けます。警告などの追加検証には `[StructureRule]` を使います。

既定の .resx で項目、モデル、共通の順に最初の空白でない文言のキーを選びます。翻訳は同じキーで登録します。未訳なら ResourceManager が同じキーで親言語、既定言語を検索します。`issue.GetMessage(culture)` で表示します。生成ファクトリを使うモデルの必須・範囲検査では、訳がない場合や書式が不正な場合、単独の生成時と同じ違反コードを返します。

[1.3.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView.Validation-1.3.0)
