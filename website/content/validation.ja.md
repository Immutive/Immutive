# Validation · 不変モデルの単独検証

取り込んだデータや保存済みのモデルを 1 回の呼び出しで検証します。**Validation** は入れ子の一覧もたどり、エラーや警告とその対象項目を返します。編集セッションも UI も不要です。

## 取り込み前に点数を検証する {#standalone}

モデルのプロジェクトで [`Immutive.StructuralView.Validation`](../guide/#packages) を参照します。NuGet ではスキーマと生成器を提供する [Core](../core/) と、生成時の検証に使う [Invariants](../invariants/) が入ります。

<!-- next -->
開発版では[同じ版のソースプロジェクト](../guide/#packages)を使います。公開済みの Core 単体では実行できません。
<!-- /next -->

レコードの**プロパティ**に `Range` を付けます。生成された完全なスキーマの [`Validate`](../api/structurevalidation/#member-validate) に、構築済みのモデルを渡します。

{{code:validationModel}}

{{code:validationCheck}}

**101 点は範囲外**です。`$/Points` に `RangeAttribute` のエラーが 1 件出ます。**100 点**に変えると `valid` は true、問題は 0 件です。レコード自体は変わりません。

[サンプル一式]({{base}}sample.zip)を展開し、Editing を使わずに検証するプロジェクトを実行します。

```sh
dotnet run --project website/validation
```

[ValidationTour.cs]({{github}}/website/sample/ValidationTour.cs) では `Immutive.StructuralView` と `System.ComponentModel.DataAnnotations`、LINQ、翻訳には `System.Globalization` を使います。

| 検証したいもの | 選び方 |
|---|---|
| 1 か所で使う数値 1 つ | C# で直接範囲を調べても十分です。 |
| 一覧を含む構築済みのモデル | `Validate` で同期的に検証します。入力の変換、外部への問い合わせ、警告時の判断、保存はアプリが担当します。 |
<!-- editing -->
| 構築前の入力途中の値 | [Editing](../editing/#input) で下書きの型付きの値にも同じ規則を使えます。[外部への問い合わせ](../editing/#external)を必須にでき、警告のある保存には[確認](../editing/#commit)が必要です。 |
<!-- /editing -->

## 検証規則を選ぶ {#rules}

開始 18 時・終了 9 時の予約は、それぞれの時刻が範囲内でも順序が逆です。終了が 21 時なら警告を出します。

| 検証対象 | 宣言 | 違反時の結果 |
|---|---|---|
| 単一の項目 | DataAnnotations の `Range`、`StringLength`、`RegularExpression` など | 項目にエラーが出ます。null を許さない場合は `Required` も指定します。 |
| 項目間の関係や独自の条件 | static な `bool` メソッドに [`StructureRule`](../api/structureruleattribute/) | false なら指定した全項目に対して違反が 1 件出ます。 |
| 注意を促したいが許容する値 | 規則に `Warning = true` | `Issues` に警告が残ります。警告だけなら `IsValid` は true です。 |
| インスタンスや検証コンテキストが必要な条件 | 独自の `ValidationAttribute` または [`IValidatableObject`](#integrate) | 返した項目にエラーが出ます。項目名がなければ属性の対象かオブジェクトに付きます。 |

<!-- editing -->
[生成時にも検証するモデル](../invariants/#dispatch)では、検証属性は `int` と `int?` の `Range(int, int)` に限られます。たとえば速達でだけ日付を必須にする場合は、`DateOnly?` の null を `Invariant` 規則で判定します。

[Invariants](../invariants/) を使うモデルで、下書きに必須の `string` が欠けているときは、その項目に `RequiredAttribute` のエラーが出ます。この値を使う `StructureRule` は、引数を `string?` にすると null の場合も実行されます。`string` の場合は入力があるまで保留されます。空文字列はどちらでも評価します。
<!-- /editing -->

{{code:validationWindow}}

`nameof` で CLR のメンバー名を引数順に指定し、型を一致させます。規則ごとに固有のメソッド名を付け、値引数を 1 つ以上取ります。`Code` の既定はメソッド名、`ErrorMessage` の既定はコードです。同じ入力から同じ結果を返し、副作用のない規則にします。例外を投げると検証が中断するため、通常の違反では false を返します。

## エラーと警告を見分け、対象項目を特定する {#issues}

| 開始・終了 | [`IsValid`](../api/structurevalidationresult/#member-isvalid) | [`Issues`](../api/structurevalidationresult/#member-issues) |
|---|---|---|
| `(9, 17)` | true | なし |
| `(18, 9)` | false | `Order` エラー **1 件**。対象は `$/Start` と `$/End` の **2 項目** |
| `(9, 21)` | true | `$/End` に `RegularHours` 警告 1 件 |

{{code:validationPaths}}

読み取り順にかかわらず、`affected` には **Start = 18** と **End = 9** が入ります。ここでは結果が 1 件と分かっているので `Single()` を使います。アプリでは `Issues` を列挙します。

| 目的 | 使うもの |
|---|---|
| 規則と重大度を識別する | `Code` と `Warning` |
| [`Read`](../selection/) の項目と照合する | 型付きの `Paths`。[注文と明細の検査]({{github}}/tests/ValidationContracts/Program.cs)ではパス全体を使い、注文の `$/Period/Start` と明細 7 の `$/Rows/7/Period/Start` を区別します。 |
| 位置や[翻訳した文言](#messages)を表示する | 位置の文字列は `Targets`、文言は `GetMessage`。異なるキーが同じ文字列になる場合があります。 |

## 再検証せずに言語を切り替える {#messages}

{{code:validationMessages}}

同じ[違反](../api/structureviolation/)から「開始時刻は終了時刻より前にしてください。」と「Start must precede end.」が得られます。[`GetMessage`](../api/structureviolation/#member-getmessage) は翻訳が見つからなければ `Message` を返します。

[Model.cs]({{github}}/website/sample/Model.cs) で `[assembly: StructureDisplayResource(typeof(Labels))]` を指定し、[既定言語]({{github}}/website/sample/Labels.resx)と[日本語]({{github}}/website/sample/Labels.ja.resx)に次のキーを用意します。

| リソースキー | 内容 |
|---|---|
| `HourRange_Start` | [表示](../display/)と共有できる項目名 |
| `Range` | 全モデル共通。属性名の末尾の `Attribute` は省きます。`{0}` は項目名、`{1}` と `{2}` は下限と上限です。 |
| `HourRange_Range` | 英語で開始・終了の両方に使う時間専用の文言です。 |
| `Policy_TimeoutMs_Range` | この項目だけに単位 ms を付けます。 |
| `HourRange_Order`、`HourRange_RegularHours` | 型名と規則のコードを組み合わせ、文全体を登録します。 |

**共通の訳を一度登録し、必要な箇所だけ上書きできます。** 例えば終了時刻は `HourRange_End_Range` → `HourRange_Range` → `Range` の順に探します。終了が 25 なら英語はモデル専用の書式を使います。日本語は共通の `Range` があるので、英語の専用書式に切り替わりません。空白の文言は飛ばし、どのキーもなければ親言語、既定言語の順に探します。

[Invariants のテンプレート](../invariants/#shared)をそのまま共用できます。必須条件なら `Required`、長さなら `StringLength` が共通キーです。項目のキーには CLR 名を使います。`StructureRule` は規則のコードを使い、複数項目ならモデルと共通の 2 段階です。文言は波括弧も含めそのまま表示するため、書式を持つ属性と独自規則には別々のキーを使います。

[`GetMissingTranslations`](../api/structurevalidation/#member-getmissingtranslations) は親言語で補わず、指定言語のファイルを調べます。モデルの構築や規則の実行は不要です。`includeValidation: true` で宣言したメッセージも含め、動的な文言には `StructureResourceKey` を追加します。各規則について候補のどれかがあれば十分です。`ErrorMessageResourceName` や追加のキーを指定した場合は、そのキー自体が必要です。例の `ja` には不足がありません。

## 既存の検証処理と組み合わせる {#integrate}

`IValidatableObject.Validate` から項目名を含む `ValidationResult` を返せます。予約済みの名前「system」では `$/Name` に `IValidatableObject` のエラーが 1 件出ます。外部の文言はアプリで翻訳します。

<details><summary>予約名と、時刻の規則を Reflection で検査するコード</summary>
{{code:validationExternal}}
{{code:validationReflection}}
</details>

`reflected` では生成した呼び出しと同じ 2 つのパスを取得できます。一方、[手動で作った違反](../api/structureviolation/)では対象の文字列が `reserved` と同じでも **Paths は空**です。入力欄への移動には元の検証結果を残します。

<details><summary>外部の診断で hasLocation が false になる例</summary>
{{code:validationManual}}
</details>

## スキーマと配布時の制約を確認する {#constraints}

- **入力**　不変かつ非循環のモデルと完全なスキーマを使います。[選択](../selection/)後のスキーマでは `ArgumentException` が発生します。規則が使う読み取り可能な公開メンバーをすべて含めます。CLR の計算プロパティには属性を付けられます。対応するメンバーがない表示用の仮想項目には検証のメタデータがありません。コンストラクターが拒否した値は `Validate` に渡せません。
- **生成**　同じプロジェクトの生成スキーマからたどれるトップレベルの非ジェネリックな `partial class` や `partial record` では、生成器が `StructureRule` のシグネチャを検査して呼び出しを生成します。別のプロジェクトの規則を持つ型には [`GenerateStructureValidation`](../api/generatestructurevalidationattribute/) を明示します。不正な宣言は生成時に `SVGEN005`、実行時に `InvalidOperationException` になる場合があります。
- **配布**　既定では生成した呼び出しを使い、なければ Reflection を使います。メタデータの取得には常に Reflection を使います。トリミング時はメンバー、属性、規則のメソッドを保持し、[配布時の構成](../adoption/)で代表的なモデルを検証してください。

[Validation API](../api/structurevalidation/) · [キー、辞書、計算項目の検査]({{github}}/tests/ValidationContracts/SchemaIdentity.cs) · [翻訳の検査]({{github}}/tests/ValidationContracts/TranslationAudit.cs)
