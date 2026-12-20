# Validation · 不変モデルの単独検証

入力チェックや取り込み時のデータ検証に使えます。保存済みのスナップショットも対象にできます。1 回の呼び出しでスキーマをたどり、各項目の値と項目間の関係を調べ、エラー・警告と対象の位置を返します。**編集セッションも UI も不要です。**

## 101 点を範囲外と判定する {#standalone}

モデルのプロジェクトで [`Immutive.StructuralView.Validation`](../guide/#packages) を参照します。NuGet では依存先の [Core](../core/) からスキーマとソース生成器が入ります。名前空間は `Immutive.StructuralView` と `System.ComponentModel.DataAnnotations` を使います。以下の例は LINQ と `System.Globalization` も使います。

<!-- next -->
開発版を試す場合は同じリビジョンの[ソースプロジェクト](../guide/#packages)を使ってください。公開済みの Core パッケージ単体ではこの例を実行できません。
<!-- /next -->

位置指定レコードでは、生成される**プロパティ**に `Range` を付けます。

{{code:validationModel}}

呼び出し側のメソッドで、構築済みの値を [`Validate`](../api/structurevalidation/#member-validate) に渡します。

{{code:validationCheck}}

**`valid` は false** です。エラーは 1 件で、コードは `RangeAttribute`、対象は `$/Points` です。`new Score(100)` なら検証に成功し、問題は 0 件です。入力したレコードはそのまま残ります。

[サンプル一式]({{base}}sample.zip)を展開し、展開先で実行します。このプロジェクトは Core と Validation だけを参照します。このページの検査は [ValidationTour.cs]({{github}}/website/sample/ValidationTour.cs) にあります。

```sh
dotnet run --project website/validation
```

数値 1 つなら範囲を直接調べても十分です。同じ型が複数の行に現れる場合や、一つの規則で複数の項目を検査する場合は、Validation がスキーマに沿って構造をたどり、行を識別し、対象の値に戻れるパスを返します。取込時と編集時に同じ規則を使えます。

## 検証規則を選ぶ {#rules}

予約の開始時刻が `18`、終了時刻が `9` なら、個々の時刻は範囲内でも順序が逆です。終了時刻が `21` なら警告付きで許容します。

{{code:validationWindow}}

| 目的 | 書き方 | 違反時の結果 |
|---|---|---|
| 必須、範囲、長さ、パターン | DataAnnotations の `Required`、`Range`、`StringLength`、`RegularExpression` など | その項目のエラー。null を許さない場合は `Required` も指定します。 |
| 単項目や複数項目に独自の条件を付ける | static な `bool` メソッドに [`StructureRule`](../api/structureruleattribute/) を付ける | false を返すと指定した全項目を対象に 1 件の違反が出ます。`Code` の既定はメソッド名、`ErrorMessage` の既定はコードです。 |
| 注意を促しながら値を許容する | 規則に `Warning = true` を付ける | 警告は結果に残ります。警告だけなら `IsValid` は true です。 |
| 構築後のオブジェクト全体や検証コンテキストを使う | 独自の `ValidationAttribute` または [`IValidatableObject`](#integrate) | 返した項目がエラーの対象です。項目名がなければ属性の対象またはオブジェクトに付きます。 |

`nameof` には **CLR のメンバー名**を引数順に指定し、引数の型を宣言と一致させます。規則ごとに固有のメソッド名を付け、1 つ以上の値引数を取ります。同じ入力から同じ結果を返し、副作用を持たない規則にします。例外を投げると検証が中断するため、通常の違反では false を返します。

## 違反した項目をすべて特定する {#issues}

{{code:validationPaths}}

| 入力 | [`IsValid`](../api/structurevalidationresult/#member-isvalid) | [`Issues`](../api/structurevalidationresult/#member-issues) |
|---|---|---|
| `(9, 17)` | true | なし |
| `(18, 9)` | false | `$/Start` と `$/End` を対象に `Order` エラー 1 件 |
| `(9, 21)` | true | `$/End` を対象に `RegularHours` 警告 1 件 |

`Single()` は結果が 1 件と分かっているこの例で使います。アプリでは `Issues` を列挙し、`Code` で処理を分け、`Warning` で警告を見分け、`Paths` で [`Read`](../selection/) の値と照合します。読み取り順にかかわらず `Start = 18` と `End = 9` を取得できます。同名の項目が複数行に現れる場合は、**パス全体**をキーにしてください。[注文と明細の検査]({{github}}/tests/ValidationContracts/Program.cs)では同じ時間帯を 2 か所で使い、`$/Period/Start` と `$/Rows/7/Period/Start` で注文自体と明細 7 を区別します。

`Targets` は診断用の文字列です。型の違うキーが同じ文字列になることがあります。[違反を手動で構築](../api/structureviolation/)すると対象は文字列のみで、`Paths` は空になります。入力欄への移動に使う場合は元の検証結果を残します。

## 再検証せずに言語を切り替える {#messages}

{{code:validationMessages}}

同じ[違反](../api/structureviolation/)から「開始時刻は終了時刻より前にしてください。」と「Start must precede end.」が得られます。[Model.cs]({{github}}/website/sample/Model.cs) で `[assembly: StructureDisplayResource(typeof(Labels))]` を指定し、[既定言語]({{github}}/website/sample/Labels.resx)と[日本語]({{github}}/website/sample/Labels.ja.resx)のファイルに次のキーを用意しています。

| リソースキー | 用途 |
|---|---|
| `HourRange_Start` | 項目名。[表示](../display/)と検証で共有できます。 |
| `HourRange_Start_Range` | 属性の文言。`{0}` は項目名、`{1}` と `{2}` は下限と上限です。末尾の `Attribute` は省きます。 |
| `HourRange_Order`、`HourRange_RegularHours` | 型名と規則のコードを組み合わせ、文全体を登録します。 |

[`GetMessage`](../api/structureviolation/#member-getmessage) は指定言語で翻訳を探し、解決できなければ `Message` を返します。[`GetMissingTranslations`](../api/structurevalidation/#member-getmissingtranslations) は親言語で補わず、指定言語のファイルを調べます。`includeValidation: true` で宣言したメッセージも対象になります。この例の `ja` には不足がありません。動的な文言には `StructureResourceKey` を追加指定します。検査は宣言を読み、モデルの構築や規則の実行は行いません。

## 既存の検証処理と組み合わせる {#integrate}

既存の .NET の検証処理を利用し、`IValidatableObject.Validate` から対象項目名を含む `ValidationResult` を返せます。ここでは予約済みの名前を検出します。

{{code:validationExternal}}

{{code:validationReflection}}

`reserved` には `$/Name` を対象にした `IValidatableObject` のエラーが 1 件あります。外部の検証処理が返す任意の文言はアプリ側で翻訳します。`reflected` では先ほどの時刻の規則を Reflection で呼び、生成した呼び出しと同じ 2 つのパスを取得します。

同じ文字列を持つ外部の診断を並べることもできます。次の例では対象が同じ `$/Name` でも、型付きのパスは渡せないので `hasLocation` は false です。

{{code:validationManual}}

## スキーマと配布時の制約を確認する {#constraints}

- **検証対象**　不変かつ非循環のスナップショットを完全なスキーマで検証します。[選択](../selection/)後のスキーマを渡すと `ArgumentException` が発生します。規則が使う読み取り可能な公開メンバーをすべて含めてください。CLR の計算プロパティには属性を付けられます。対応するメンバーがない表示用の仮想項目には検証のメタデータがありません。
- **生成**　同じプロジェクトの生成スキーマからたどれるトップレベルの非ジェネリックな `partial class` または `partial record` では、生成器が `StructureRule` を検出し、シグネチャを検査して呼び出しコードを生成します。別のモデルプロジェクトの型には [`GenerateStructureValidation`](../api/generatestructurevalidationattribute/) を明示できます。規則の宣言が不正なら生成時に `SVGEN005`、実行時の検出では `InvalidOperationException` になる場合があります。
- **配布**　既定では生成された呼び出しを使い、なければ Reflection で呼びます。メタデータの取得にはどちらも Reflection を使います。トリミング時はメンバー、属性、規則のメソッドを保持し、[配布時の構成](../adoption/)で代表的なモデルを検証してください。
- **アプリの担当**　`Validate` は構築済みのモデルを同期的に検証します。入力の変換、外部への問い合わせ、警告時の判断、保存はアプリが受け持ちます。コンストラクターが拒否した値は渡せません。

<!-- editing -->
[Editing](../editing/#input) では構築前の下書きの値も検査できます。インスタンスを必要とする規則は候補を構築した後、保存前に実行します。セッションでは警告に[明示的な確認](../editing/#commit)が必要です。外部への問い合わせは [`ValidateWithAsync`](../editing/#external) で登録できます。
<!-- /editing -->

[Validation API](../api/structurevalidation/) · [キー、辞書、計算項目の検査]({{github}}/tests/ValidationContracts/SchemaIdentity.cs) · [翻訳の検査]({{github}}/tests/ValidationContracts/TranslationAudit.cs)
