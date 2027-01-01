# Invariants · モデルの生成前に検証する

**終了が開始より早い配送時間帯は作れません。** `Immutive.Invariants` でモデルを作るときに、開始と終了の両方を検証します。どちらも出荷から 0～60 分の整数で表し、開始と終了は同時でも構いません。

.NET 10 で動作し、StructuralView のスキーマは不要です。

## モデルと規則を定義する {#model}

以下は [Program.cs]({{github}}/website/invariants/Program.cs) の抜粋です。`DeliveryWindow` が時間帯を、`Text` が翻訳リソースを表します。開始を `Start`、終了を `End` として、`InOrder` で前後関係を調べます。

{{code:invariantModel}}

最上位に非ジェネリックな `sealed partial class` または位置パラメーターのない `sealed partial record` を 1 か所で宣言します。生成器が非公開のコンストラクターと 2 つの公開ファクトリを追加します。

この例の `Text` は[違反の翻訳](#messages)に使います。コードと対象の項目名だけで十分な場合は、`Text` クラスを省き、`[GenerateInvariantFactory]` と書けます。

- `partial` は型にだけ付けます。状態は初期値のない公開の get 専用自動プロパティにします。検証した値を getter で変更できないように、手書きの getter や `partial` プロパティは [INV001](../api/generator/#INV001) で拒否されます。
- `bool`、`char`、8・16・32・64 ビットの符号付き・符号なし整数、`float`、`double`、`decimal`、`DateOnly`、`TimeOnly`、`DateTime`、`DateTimeOffset`、`TimeSpan`、`Guid`、列挙型と、これらの null 許容型を使えます。文字列は `string` と `string?` を選べます。[子モデル](#plan)には、同じコンパイルでファクトリを生成する別の型を指定できます。独自の構造体、コレクション、自分自身の型、別アセンブリの子モデルは対象外です。
- DataAnnotations では `int` と `int?` に両端を含む `Range(int, int)` を指定できます。`int?` の null は範囲検査を通ります。必須条件は静的メソッドで定義します。ほかの検証属性は [INV002](../api/generator/#INV002) で拒否されます。

静的メソッドには [`Invariant`](../api/invariants-invariantattribute/) で指定した順に値が渡ります。範囲外の値でも例外を投げずに判定できる、副作用のない規則を定義します。違反した場合は両方のプロパティが報告されます。

Invariants 1.2.0 では、属性に `GenerateRules = true` を追加すると `DeliveryWindow.Rules` から `Members` に `Start` を含む規則を選べます。`new DeliveryWindow.Input(30, 20)` を各規則の `IsSatisfied` に渡すと、範囲は true、前後関係は false です。確定時はこの入力の `Evaluate()` で全体を検証します。

Invariants 1.3.0 で `GeneratePartial = true` を指定して `new DeliveryWindow.Partial { Start = 61 }.Evaluate()` を呼ぶと、`Missing` に End が残り、範囲違反の `DeclaredRange` は 0～60 を示します。他の規則でさらに制限される場合もあります。0 や null の代入は指定済みです。全項目がそろい、モデルが null 以外の場合だけ受け付けます。

Invariants 1.4.0 では `Start >= 30`、`Start <= End`、`End <= 20` を別々の規則にすると [INV005](../api/generator/#INV005) が矛盾を示します。期限を 30 に延ばせる場合は上限を直すと開始も終了も 30 の時間帯が成立します。診断が出ない場合も成立は保証されません。

Invariants 1.5.0 の[任意の解析ツール]({{github}}/src/Immutive.Invariants/README.ja.md#成立範囲と変更の影響を調べる)で、信頼済みのビルドに対して `--analyze Factories.dll Factories.DeliveryWindow End=20 --change End=19` を試すと、開始20だけが新たに拒否されます。ツールは入力例を表示します。未完了の場合は確認した部分だけの結果です。

1.6.0 では[同じツール]({{github}}/src/Immutive.Invariants/README.ja.md#成立例か矛盾する規則を探す)で信頼済みの Release ビルドを指定し、`--solve Factories.dll Factories.DeliveryWindow Start=21 End=0..20 --minimum` を試せます。この範囲では `InOrder` だけで全候補が除外されます。`Start=20` に変えると `End=20` が見つかります。未対応の命令や完了前の上限到達は終了値 2 です。

1.7.0 では、複数の数量の合計に制約がある場合などに、同じビルドで [Z3 を使う探索]({{github}}/src/Immutive.Invariants/README.ja.md#2倉庫の出荷数を-z3-で調べる)に切り替えられます。`--solve` に `--z3` と別途導入した実行ファイルの絶対パスを渡したときだけ起動します。

1.8.0 では [金額と承認条件から受注できる入力を探す]({{github}}/src/Immutive.Invariants/README.ja.md#金額と承認条件から受注できる入力を探す)ことができます。`--solve` に `--finite` を追加し、全項目の範囲や値を指定します。金額の丸めや支払方法による分岐には、既存の C# 規則を使います。

## ファクトリを選ぶ {#create}

次は `Main` の抜粋です。終了を 20 分に固定し、開始だけを 10 分から 30 分に変えます。

{{code:invariantCreate}}

```text
10–20
Order: Start, End
```

違反を例外として扱うなら [`Create`](../api/generator/#Create) を使います。失敗時は [`InvariantException`](../api/invariants-invariantexception/) が発生します。画面から入力を受け取るなら、[`TryCreate`](../api/generator/#TryCreate) で成否と[違反一覧](../api/invariants-violation/)を一度に取得できます。

- **10, 20** は有効な時間帯です。**20, 20** も成功します。`TryCreate` の成功時には非 null のモデルと空の一覧を受け取ります。
- **30, 20** では戻り値が `false`、モデルが `null` です。一覧にはコードが `Order`、対象が `Start` と `End` の違反が 1 件入ります。両方の入力欄に理由を表示できます。

一部だけを変更するときも、変更しない項目と一緒にファクトリへ渡します。例えば終了時刻を維持するには `DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors)` を使います。開始が終了を超えると `updated` は null になり、元の `window` は変わりません。

`string` に null が渡ると `RequiredAttribute` 違反が返ります。その値を必要とする不変条件は保留し、ほかの条件は引き続き評価します。`string?` は null も規則に渡します。

## 1 件の違反を日英で表示する {#messages}

ファクトリが入力を判定するのは 1 回です。利用者が言語を切り替えたら、同じ違反の [`GetMessage`](../api/invariants-violation/#member-getmessage) に表示言語を渡します。`Create` を使った場合は `InvariantException.Violations` から違反を取り出せます。

{{code:invariantMessages}}

**30, 20** の場合は「End cannot be earlier than start.」「終了時刻を開始時刻以降にしてください。」の順に表示されます。どちらもコードは `Order`、対象は `Start` と `End` です。

[Text.resx]({{github}}/website/invariants/Text.resx) と [Text.ja.resx]({{github}}/website/invariants/Text.ja.resx) をプロジェクトの直下に置きます。この例ではルート名前空間とリソース名に合わせて、型の完全名を `Factories.Text` にしています。`ja-JP` では親言語の `ja`、`en-US` では既定の英語のファイルが使われます。

### 共通の文言を使い、特定の項目だけ変更する {#shared}

日英とも開始時刻には項目専用、終了時刻には型専用のキーを使います。

| 入力 | 共通のキーと英語の表示 | 日本語の表示 |
|---|---|---|
| **-1, 20** | `DeliveryWindow_Start_Range` · Choose a start time between 0 and 60 minutes. | 開始時刻は0～60の範囲で指定してください。 |
| **10, 61** | `DeliveryWindow_Range` · End time must be between 0 and 60 minutes. | 終了時刻は0～60の範囲で指定してください。 |

既定の .resx で項目、モデル、共通の順に最初の空白でない文言のキーを選びます。翻訳は同じキーで登録します。未訳なら ResourceManager が同じキーで親言語、既定言語を検索します。

| 規則 | 既定ファイルでの選択順 | 文言の扱い |
|---|---|---|
| 範囲 | `Type_Member_Range` → `Type_Range` → `Range` | `{0}` は項目の表示名、`{1}` は下限、`{2}` は上限です。 |
| 必須の参照型 | `Type_Member_Required` → `Type_Required` → `Required` | `{0}` は項目の表示名です。 |
| 1 項目の独自規則 | `Type_Member_Code` → `Type_Code` → `Code` | 波括弧も含めてそのまま表示します。 |
| 複数項目の独自規則 | `Type_Code` → `Code` | そのまま表示します。例では `DeliveryWindow_Order` を使います。 |

表示名と文言のキーは分けてください。例えば `Limit.Range` の表示名を `Limit_Range`（範囲）にした場合、そのキーはモデル別の範囲メッセージにも一致します。`Limit_Range_Range` に項目専用の文言を登録するか、`[Display]` で表示名に別のリソースを指定します。翻訳ファイルは最初の参照までに配置してください。

`Type` はモデルの型名、`Member` はプロパティ名です。項目の表示名には既定で `Type_Member` を使います。独自規則の `Code` の既定値はメソッド名です。文言が見つからない場合や、選んだ書式に誤りがある場合は、`GetMessage` が `RangeAttribute` などの違反コードを返します。[単独利用のテスト]({{github}}/tests/InvariantsContracts/Program.cs)でも確認できます。

<!-- validation -->
スキーマを使う場合は、`ResourceType` を省いて、モデルまたはアセンブリの `[StructureDisplayResource(typeof(Text))]` で同じリソースを指定できます。モデル、アセンブリ、生成属性の順で参照します。生成属性にも指定する場合は同じ型を使い、異なる型なら [INV002](../api/generator/#INV002) で検出します。別のアセンブリからスキーマを生成する場合は、生成先からも参照できるリソース型にします。文言の書式は [Validation](../validation/#messages) と共通です。許容できる値に注意を促すときは Validation の[警告](../validation/#rules)を使います。不変条件に違反した場合は必ずモデルの生成を中止します。
<!-- /validation -->
<!-- editing -->

[Editing](../editing/#input) で型変換した下書きを検証するときも同じ書式を使うので、保存前から訳文を共有できます。
<!-- /editing -->

## 速達のときだけ出荷日を必須にする {#dispatch}

通常便では日付を後から決められます。出荷日と規則の引数をどちらも `DateOnly?` にすると、未入力の null も規則に渡ります。

{{code:dispatchModel}}

{{code:dispatchCreate}}

最初の 2 件は成功します。日付のない速達では `accepted` が false になり、`CanShip` の違反が配送方法と出荷日を指します。ファクトリは日時を変換せず、`DateTime.Kind` や `DateTimeOffset.Offset` も保持します。

列挙型の未定義値やフラグの組み合わせもそのまま規則に渡ります。この例では `_ => false` で未知の配送方法を拒否します。

### 項目を省略したときだけ元の値を残す {#draft}

速達から通常便に切り替え、出荷日を取り消す場面を考えます。アプリ側に編集用の型を用意すると、入力途中の値を保持しながら元の `Dispatch` を有効な状態に保てます。

{{code:dispatchDraft}}

現在の値を写してから編集します。利用者が確定を試みるたびに、編集後の全項目をまとめて `TryCreate` に渡します。

{{code:dispatchUpdate}}

- `retained` は配送方法を既定値の `Service.Standard` に変更します。`ShipDate` を省略したので 2 月 29 日のままです。
- `cleared` は出荷日に `null` を明示します。速達には出荷日が必要なため、`canClear` は false、`invalid` は null になります。
- その編集内容を保ったまま通常便に切り替えると、両方の変更が条件を満たします。`changed` が true のときだけ元の値を `replacement` に置き換えます。

JSON で一部の項目を受け取る場合は、編集前に各項目の有無を確認してください。null 許容型の値だけでは、省略と明示的な `null` を区別できません。

## 時間帯と期限をまとめて変更する {#plan}

時間帯自体が妥当でも、配送期限を過ぎる場合があります。この条件は親モデルで検証します。`DeliveryWindow`、`Dispatch` と同じプロジェクトに次の型を宣言します。

{{code:planModel}}

上で作った通常便の `standard` と 10～20 分の `window` から始めます。通常便の設定をそのまま使い、時間帯を 30～40 分に移します。

{{code:planUpdate}}

期限が元の 20 分のままでは、`fits` が false、`rejected` が null になり、`conflicts` に `Window` と `Deadline` を対象とする `WithinDeadline` 違反が入ります。期限も同時に 40 分に変えると成功します。元の計画は変わりません。

ファクトリは、検証済みの子を再検証せずに使い、親の規則を判定します。必須の子が null なら `RequiredAttribute` 違反となり、その子を必要とする規則だけを保留します。`DeliveryWindow?` を使う場合は、規則の引数も `DeliveryWindow?` にして null を扱います。Immutive.Immutability の `[Immutable]` を併用すると、ビルド時に不変性も検査できます。この属性だけでは子モデルに指定できません。

<!-- editing -->
生成エディターで子オブジェクトを必要とする規則を判定するのは親の構築時です。拒否理由を表示するには、`TryBuild` が返す `InvariantException` を確認してください。下書きにエラーがなくても親の構築が失敗する場合があります。
<!-- /editing -->

<!-- query -->
## 希望に最も近い開始時刻を提案する {#query}

開始を 30 分後に変更したいという入力に対し、終了を 20 分後に固定したまま、利用者が採用できる修正案を探します。Invariants 1.1 では、既存のファクトリを呼んで失敗時に null を返す関数を [`Scan`](../api/invariants-invariantquery/#member-scan) に渡します。

{{code:invariantQuery}}

[`Integers`](../api/invariants-invariantquery/#member-integers) は 30、29、31、28、32 の順で候補を返します。希望値からの距離が同じなら小さい値が先です。20 回目の検証（`CheckedCount`）で初めて条件を満たし、`Input` に 20、`Model` に検証済みの時間帯 20–20 が入ります。元の時間帯は 10–20 のままです。

`maxMatches: 1` で探索を終えるため、[`IsFeasible`](../api/invariants-invariantqueryresult-2/#member-isfeasible) は `true`、`IsComplete` は `false` です。検証を 19 回で打ち切ると成立するかは未確定（`null`）です。21～30 分の範囲をすべて調べると、その範囲では成立しない（`false`）とわかります。

開始時刻の選択肢をすべて表示するには、範囲全体を昇順に検証します。同じ規則で 0～20 分の値が得られます。

{{code:invariantChoices}}

列挙に副作用のない入力を使ってください。`Scan` は全件を検証したかどうかを判定するため、上限に達した後もファクトリを呼ばずに列挙を 1 回進めることがあります。各検証で `TryCreate` を呼ぶため、入力の記録を有効にすると試した値も記録されることがあります。
<!-- /query -->

## 手元で実行する {#run}

[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで実行します。

```sh
dotnet run --project website/invariants
```

<!-- next -->
この例では表示中のコミットのソースを使います。ライブラリと生成器の参照方法は `website/invariants/Factories.csproj` で確認できます。ファクトリは Invariants の生成器が作ります。
<!-- /next -->
<!-- stable -->
モデルを宣言するプロジェクトに [`Immutive.Invariants`](../guide/#packages) を追加します。生成器とアナライザーが同梱されています。
<!-- /stable -->

[ビルド時の診断](../api/generator/#INV001)で、未対応のモデル定義、不正な規則、型の内部からのコンストラクター直接呼び出しを検出できます。Reflection、unsafe、診断を抑止した場合は保証の対象外です。

<!-- validation -->
すでに作成したモデルの問題箇所を調べるには [Validation](../validation/) を使います。`schema.Validate(model)` は完全なスキーマを使います。ファクトリの生成器は公開 `Validate` メソッドを追加しません。
<!-- /validation -->

## この版の品質報告 {#quality}

[計測結果と再現手順]({{github}}/eng/quality/README.ja.md)では、.NET 10 と 11 で検査したランタイムの行・分岐、40 型の生成量、利用側の DLL と IL、手書き版に対するビルド時間を確認できます。IL は DLL の内数です。時間比は計測環境での比較値です。

<!-- next -->
このページの検査対象は表示中のコミットのソースに限ります。
<!-- /next -->
<!-- stable -->
[GitHub Release の対象パッケージと検証記録](https://github.com/Immutive/Immutive/releases/tag/invariants/v{{invariantsVersion}})を確認してください。配布前の計測結果をそのまま示します。NuGet のリポジトリ署名付きファイルとはハッシュが異なります。
<!-- /stable -->
