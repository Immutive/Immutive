# 導入と実行

点の比較には **Core だけ**を使います。サンプルの対象は `net10.0`、C# 14 以降です。.NET 8 のままのアプリには直接組み込めません。

## 手元で実行する {#run}

.NET 10 SDK、または .NET 11 SDK と .NET 10 ランタイムを用意します。[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで実行してください。

```sh
dotnet run --project website/quickstart
```

**出力は 2 行**。点 A と B の X 座標が変わります。

```text
A: 10 -> 15
B: 20 -> 25
```

`website/quickstart/Program.cs` で B の X を 25 から 20 に戻すと、A の変更だけが残ります。

<details><summary>Program.cs 全体を表示してコピーする</summary>
{{code:starter}}
</details>

## 自分のアプリで使う {#packages}

<!-- next -->
| 試す範囲 | 参照するもの |
|---|---|
| 上の比較だけ | [NuGet の Core {{testedCore}}](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}) でも実行を確認済み |
| この開発版の機能 | 同じコミットのソース。ダウンロードした例もこの構成 |

開発版では、展開した `website/quickstart/Sample.props` の `ProjectReference` を参考に、モデルのプロジェクトからの相対パスに直します。生成器には `OutputItemType="Analyzer"` と `ReferenceOutputAssembly="false"` を指定します。
<!-- /next -->
<!-- stable -->
サンプルでは NuGet の依存関係をこのリリースに固定しています。利用側も同じ版にそろえます。
<!-- /stable -->

[プロジェクト別の参照](../overview/#projects)を選びます。スキーマを生成する場合、Core の NuGet パッケージには生成器が付属します。モデル側で生成し、利用側で `Immutive.StructuralView` とモデルの名前空間をインポートして再ビルドします。

<!-- invariants -->
[生成時の検証](../invariants/#run)だけなら `Immutive.Invariants` とその生成器を使います。サンプルの設定は `website/invariants/Factories.csproj` で確認できます。
<!-- /invariants -->

{{references}}

## 生成されたプロパティが見つからないとき {#troubleshoot}

- **.NET 8 のアプリ**　SDK を更新してもアプリの対象は変わりません。`net10.0` を参照できるか、プロジェクトの `TargetFramework` を確認します。
- **モデル側**　生成器の診断を確認します。位置指定レコードのキー属性は `property:` に付けます。`field:` は非公開のバッキングフィールドに付くことがあります。

## 追加の演習を実行する {#app}

[目的別に 1 つ試す](../examples/#quick)か、展開先で次の検査をまとめて実行します。

{{install}}

[サービス設定](../examples/#service)の変更 2 件を JSON と Markdown の表で確認できます。検査の入口は `website/sample/Program.cs` です。

<details><summary>デバッガーで比較前の値を確認する</summary>
<p><code>website/sample/Exercises.cs</code> の <code>selected.Read(before)</code> の直後にブレークポイントを置きます。点 A の X 座標は <code>current.Value</code> で、値は 10 です。</p>
</details>
