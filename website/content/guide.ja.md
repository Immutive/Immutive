# 導入と実行

チュートリアルの比較は Core パッケージだけで実行できます。

## 手元で実行する {#run}

[サンプル一式]({{base}}sample.zip)を展開し、そのフォルダーで次のコマンドを実行します。.NET 10 SDK、または .NET 11 SDK と .NET 10 ランタイムが必要です。

```sh
dotnet run --project website/quickstart
```

実行すると `A: 10 -> 15` と `B: 20 -> 25` の 2 行が表示されます。`website/quickstart/Program.cs` の B の `X` を 25 から 20 に戻して実行すると、A の変更だけが残ります。

<details><summary>Program.cs 全体を表示してコピーする</summary>
{{code:starter}}
</details>

## 追加の演習を実行する {#app}

同じフォルダーからサンプルの検査をまとめて実行できます。

<!-- next -->
このダウンロードには開発版のソースが含まれます。このサイトと同じリビジョンで検査できます。NuGet の最新版を入れると使える API が異なる場合があります。
<!-- /next -->

<!-- stable -->
サンプルは選択中のリリースの NuGet パッケージに依存関係を固定しています。自分のプロジェクトにも同じ版を追加してください。
<!-- /stable -->

{{install}}

[応用例](../examples/#service)の変更 2 件が JSON と Markdown の表で出力されます。検査の入口は `website/sample/Program.cs` です。

点 A の座標を調べるには、`website/sample/Exercises.cs` の `selected.Read(before)` の直後にブレークポイントを置きます。`current.Value` が変更前の X 座標 **10** になっていることを確認してください。

## 自分のアプリに必要なパッケージを選ぶ {#packages}

この例は `net10.0` と C# 14 以降を使います。比較には `Immutive.StructuralView` を使います。Core パッケージに生成器が付属します。モデルを別プロジェクトに置くときは、モデル側で生成器を使い、参照する側も同じ版で再ビルドしてください。`Immutive.StructuralView` とモデルの名前空間をインポートします。

<!-- next -->
**公開版で比較だけを試す場合**　上の最小例は [NuGet の Core {{testedCore}}](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}) でも実行を確認しています。開発版の検証・編集・UI を使うには、必要なプロジェクトを同じコミットから参照してください。

**開発版を試す場合**　展開した `website/quickstart/Sample.props` の `ProjectReference` を参照し、モデル側のプロジェクトに合わせて相対パスを調整します。生成器の参照では `OutputItemType="Analyzer"` と `ReferenceOutputAssembly="false"` を保ちます。
<!-- /next -->

[パッケージの全体図とプロジェクト別の選び方](../overview/#dependencies)で、必要な参照を 1 つ選びます。

{{references}}

検証や編集のコードだけを先に試すには、[操作別の実行コマンド](../examples/#quick)を使います。

<!-- validation -->
取込済みのモデルを検査するには、モデル側で [Validation](../validation/) を参照します。単項目には DataAnnotations、項目間の規則には静的な bool メソッドに `[StructureRule]` を使います。検証する公開メンバーをスキーマに含め、トリミング時にもメンバーのメタデータを保持してください。
<!-- /validation -->

<!-- editing -->
応用例の[下書き](../editing/)では、元のデータを変えずに変更分を保持し、入力を検証します。比較だけなら、編集用の `[GenerateStructureEdits]` と UI パッケージは不要です。
<!-- /editing -->

## 生成されたプロパティが見つからないとき {#troubleshoot}

インストールした SDK と、プロジェクトの**対象フレームワーク**を確認します。.NET 8 のプロジェクトでは `net10.0` のライブラリを直接参照できません。モデル側のビルドで生成器の診断も確認してください。位置指定レコードのキー属性は `property:` に付けます。`field:` では非公開のバッキングフィールドに付くことがあります。
