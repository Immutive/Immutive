# スキーマを定義する

**スキーマ**は、データのどこに、どんな値があるかを表す定義です。C# の型に属性を付けると、StructuralView がビルド時にスキーマを生成します。

## 属性で起点とキーを指定する {#model}

点 A と点 B の位置を、ID と座標の一覧で表します。この小さな例に、スキーマの基本となる **スカラー・グループ・繰り返し** がすべて登場します。

{{code:basicModel}}

- `[GenerateStructureSchema("data")]` で `Data` を起点にします。`"data"` はスキーマの ID です。
- `[property: StructureSchemaKey]` で `Item.Id` をキーにします。一覧の順番が変わっても、同じ ID の要素をたどれます。ID は各一覧内で一意にしてください。重複や `null` を検出すると `ArgumentException` が発生します。

| 構成 | この例の項目 | 意味 |
|---|---|---|
| スカラー | `Id`、`X`、`Y` | それぞれが 1 つの値です。 |
| グループ | `Position` | `X` と `Y` を 1 つの座標にまとめます。 |
| 繰り返し | `Items` | 同じ構造の `Item` を 0 個以上並べます。 |

[構造ツリーを開く](../#demo)と、`Items` の中に `Id` と `Position` があり、さらに `Position` の中に `X` と `Y` があることを確認できます。

ここまでの定義だけで、Core の[ソース生成器](../api/generator/)が 2 つのプロパティを生成します。`Data.StructureSchema` はこのツリー全体の定義です。`Data.StructureFields` からは項目を型安全に選べます。

## 変更前と変更後の一覧を作る {#inputs}

`before` と `after` は、同じ型の別々の値です。元の一覧を残したまま、A と B の `X` だけを変えた一覧を作ります。`Y` は同じです。

{{code:basicInputs}}

入力には[不変で循環のないデータ](../concepts/#snapshots)を使います。2 つの一覧に共通の要素があれば、その要素を共有できます。

## 一覧全体を比較する {#compare}

先ほどのスキーマに 2 つの値を渡します。一覧を走査したり、同じ ID の要素を探したりする処理は StructuralView が行います。

{{code:basicBoth}}

[`StructureComparison`](../api/structurecomparison/) の `diff.Changes` には、変更のあった項目と変更前後の値が入ります。

| ID | 変更前の Position.X | 変更後の Position.X |
|---|---:|---:|
| A | 10 | 15 |
| B | 20 | 25 |

## A の X 座標だけを選ぶ {#select}

今度は比較の部分を次のコードに置き換えます。`ByKey("A")` で要素を指定し、`Select` でその `Position.X` だけを選びます。

{{code:basicA}}

スキーマの定義と入力は同じまま、結果は **A の 10 → 15 の 1 件** になります。[「A のみ」で試す](../?scope=a&file=compare#demo)。次に「B のみ」を選び、「B は変更しない」にチェックを入れてください。選んだ範囲では 0 件、一覧全体では 1 件の変更が残ります。

## 手元で実行する {#run}

[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで次のコマンドを実行します。.NET 10 SDK、または .NET 11 SDK と .NET 10 ランタイムが必要です。

```sh
dotnet run --project website/quickstart
```

Core だけを使う最小例です。上の表と同じ 2 件を出力します。`website/quickstart/Program.cs` の B の `X` を 25 から 20 に戻して実行すると、A の変更だけが残ります。

<details><summary>Program.cs 全体を表示してコピーする</summary>
{{code:starter}}
</details>

### 応用例を実行する {#app}

同じ仕組みで、もっと深い階層も扱えます。[Web サービスの設定を扱う例](../examples/#service)では、比較した結果を複数の画面と多言語レポートで共有します。

<!-- next -->
このダウンロードには開発版のソースが含まれます。このサイトと同じリビジョンで検査できます。NuGet の最新版を入れると使える API が異なる場合があります。
<!-- /next -->

<!-- stable -->
サンプルは選択中のリリースの NuGet パッケージに依存関係を固定しています。自分のプロジェクトにも同じ版を追加してください。
<!-- /stable -->

{{install}}

実行すると、変更 2 件を含む JSON と Markdown の表が出力されます。検査の入口は `website/sample/Program.cs` です。`Exercises.cs` の `selected.Read(service)` の直後にブレークポイントを置くと、1 項目の値を確認できます。この演習のタイムアウトを 1500 に変えて、1000 を期待する検査が失敗することを確認し、元の値に戻してください。

## 自分のアプリに必要なパッケージを選ぶ {#packages}

この例は `net10.0` と C# 14 以降を使います。比較には `Immutive.StructuralView` を使います。Core パッケージに生成器が付属します。モデルを別プロジェクトに置くときは、モデル側で生成器を使い、参照する側も同じ版で再ビルドしてください。`Immutive.StructuralView` とモデルの名前空間をインポートします。

<!-- next -->
**公開版で比較だけを試す場合**　上の最小例は [NuGet の Core {{testedCore}}](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}) でも実行を確認しています。この開発版のパッケージ一覧には、安定化を検討中の機能も含みます。

**開発版を試す場合**　展開した `website/quickstart/Sample.props` の `ProjectReference` を参照し、モデル側のプロジェクトに合わせて相対パスを調整します。生成器の参照では `OutputItemType="Analyzer"` と `ReferenceOutputAssembly="false"` を保ちます。
<!-- /next -->

{{packages}}

<!-- validation -->
取込済みのモデルを検査するには、モデル側で [Validation](../api/structurevalidation/) を参照します。単項目には DataAnnotations、項目間の規則には静的な bool メソッドに `[StructureRule]` を使います。検証する公開メンバーをスキーマに含め、トリミング時にもメンバーのメタデータを保持してください。
<!-- /validation -->

<!-- editing -->
応用例の[下書き](../editing/)では、元のデータを変えずに変更分を保持し、入力を検証します。比較だけなら、編集用の `[GenerateStructureEdits]` と UI パッケージは不要です。
<!-- /editing -->

## 生成されたプロパティが見つからないとき {#troubleshoot}

インストールした SDK と、プロジェクトの**対象フレームワーク**を確認します。.NET 8 のプロジェクトでは `net10.0` のライブラリを直接参照できません。モデル側のビルドで生成器の診断も確認してください。位置指定レコードのキー属性は `property:` に付けます。`field:` では非公開のバッキングフィールドに付くことがあります。

次は[並べ替え後も同じ要素を追う方法](../selection/)か、[自分のアプリへの導入判断](../adoption/)に進みましょう。
