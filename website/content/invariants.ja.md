# Invariants · モデルの生成前に検証する

配送時間帯の開始と終了は同時でも構いません。ただし、**終了が開始より早い時間帯は作れません**。モデルのプロジェクトで `Immutive.Invariants` を使うと、この条件を生成時に検証できます。.NET 10 で動作し、StructuralView のスキーマは不要です。

## モデルと規則を定義する {#model}

{{code:invariantModel}}

最上位に非ジェネリックな `sealed partial class` または位置パラメーターのない `sealed partial record` を 1 か所で宣言します。生成器が非公開のコンストラクターと 2 つの公開ファクトリを追加します。

- `partial` は型にだけ付けます。状態は初期値のない公開の get 専用自動プロパティにします。検証した値を getter で変更できないように、手書きの getter や `partial` プロパティは [INV001](../api/generator/#INV001) で拒否されます。
- `bool`、`char`、8・16・32・64 ビットの符号付き・符号なし整数、`float`、`double`、`decimal`、`DateOnly`、`TimeOnly`、`DateTime`、`DateTimeOffset`、`TimeSpan`、`Guid`、列挙型と、これらの null 許容型を使えます。文字列は `string` と `string?` を選べます。独自の構造体、子モデル、コレクションは対象外です。
- DataAnnotations では `int` と `int?` に両端を含む `Range(int, int)` を指定できます。`int?` の null は範囲検査を通ります。必須条件は静的メソッドで定義します。ほかの検証属性は [INV002](../api/generator/#INV002) で拒否されます。

静的メソッドには [`Invariant`](../api/invariants-invariantattribute/) で指定した順に値が渡ります。範囲外の値でも例外を投げずに判定できる、副作用のない規則を定義します。違反した場合は両方のプロパティが報告されます。

## ファクトリを選ぶ {#create}

{{code:invariantCreate}}

違反を例外として扱うなら [`Create`](../api/generator/#Create) を使います。失敗時は [`InvariantException`](../api/invariants-invariantexception/) が発生します。画面から入力を受け取るなら、[`TryCreate`](../api/generator/#TryCreate) で成否と[違反一覧](../api/invariants-violation/)を一度に取得できます。

- **10, 20** は有効な時間帯です。**20, 20** も成功します。`TryCreate` の成功時には非 null のモデルと空の一覧を受け取ります。
- **30, 20** では戻り値が `false`、モデルが `null` です。一覧にはコードが `Order`、対象が `Start` と `End` の違反が 1 件入ります。両方の入力欄に理由を表示できます。

一部だけを変更するときも、変更しない項目と一緒にファクトリへ渡します。例えば終了時刻を維持するには `DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors)` を使います。開始が終了を超えると `updated` は null になり、元の `window` は変わりません。

`string` に null が渡ると `RequiredAttribute` 違反が返ります。その値を必要とする不変条件は保留し、ほかの条件は引き続き評価します。`string?` は null も規則に渡します。

## 速達のときだけ出荷日を必須にする {#dispatch}

通常便では日付を後から決められます。出荷日と規則の引数をどちらも `DateOnly?` にすると、未入力の null も規則に渡ります。

{{code:dispatchModel}}

{{code:dispatchCreate}}

最初の 2 件は成功します。日付のない速達では `accepted` が false になり、`CanShip` の違反が配送方法と出荷日を指します。ファクトリは日時を変換せず、`DateTime.Kind` や `DateTimeOffset.Offset` も保持します。

列挙型の未定義値やフラグの組み合わせもそのまま規則に渡ります。この例では `_ => false` で未知の配送方法を拒否します。

## 手元で実行する {#run}

[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで実行します。

```sh
dotnet run --project website/invariants
```

<!-- next -->
この例は開発版のソースを使います。ライブラリと生成器の参照方法は `website/invariants/Factories.csproj` で確認できます。公開済みの Core 単体には、このファクトリを生成する機能はありません。
<!-- /next -->
<!-- stable -->
モデルを宣言するプロジェクトに [`Immutive.Invariants`](../guide/#packages) を追加します。生成器とアナライザーが同梱されています。
<!-- /stable -->

[ビルド時の診断](../api/generator/#INV001)で、未対応のモデル定義、不正な規則、型の内部からのコンストラクター直接呼び出しを検出できます。Reflection、unsafe、診断を抑止した場合は保証の対象外です。

<!-- validation -->
すでに作成したモデルの問題箇所を調べるには [Validation](../validation/) を使います。`schema.Validate(model)` は完全なスキーマを使います。ファクトリの生成器は公開 `Validate` メソッドを追加しません。
<!-- /validation -->
