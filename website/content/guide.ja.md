# 2 つの設定を比較する

「`/pay` のタイムアウトだけを延ばす」という申請で、最大試行回数も増えています。C# で両方の変更を見つけて、レビュー画面でどう見えるか確かめましょう。

## 2 項目を比較する {#compare}

[比較画面を開く](../playground/)か、[サンプルプロジェクト]({{base}}sample.zip)の `Review.cs` を手元で開きます。アプリが用意するのは、同じサービス `checkout` の [2 つの不変な `Service`](../concepts/#snapshots) です。ここでは `before` が本番 r42、`after` が申請案 A です。

{{code:both}}

`ByKey("pay")` で ID を指定してルートを追い、`Select` でそのルートの 2 項目に絞ります。`Compare` が返すのは [`StructureComparison`](../api/structurecomparison/) です。`diff.Changes` の各要素から、どこが変わったかと、変更前後の値を取得できます。

| 項目 | 本番 r42 | 申請案 A |
|---|---:|---:|
| `TimeoutMs` | 1,000 | 2,000 |
| `Retry.MaxAttempts` | 2 | 3 |

[タイムアウトだけを比較](../playground/?scope=time)すると、2 件目は比較結果から外れます。申請の可否を判断する前に、`/status` も含めた[サービス全体の差分](../playground/?scope=all)を確認してください。

## 手元で実行する {#run}

[プロジェクト一式]({{base}}sample.zip)を展開し、そのフォルダーから実行します。.NET 10 SDK、または .NET 11 SDK と .NET 10 ランタイムを用意してください。対象は `net10.0` です。架空のデータをメモリ上で検査します。

<!-- next -->
このダウンロードには開発版のソースが含まれます。このサイトと同じリビジョンで検査できます。NuGet の最新版を入れると使える API が異なる場合があります。
<!-- /next -->

<!-- stable -->
サンプルは選択中のリリースの NuGet パッケージに依存関係を固定しています。自分のプロジェクトにも同じ版を追加してください。
<!-- /stable -->

{{install}}

実行すると、変更 2 件を含む JSON と Markdown の表が出力されます。検査の入口は `website/sample/Program.cs` です。`Exercises.cs` の `selected.Read(service)` の直後にブレークポイントを置くと、1 項目の値を確認できます。この演習のタイムアウトを 1500 に変えて、1000 を期待する検査が失敗することを確認し、元の値に戻してください。

## モデルを宣言する {#model}

`Model.cs` でレコードを定義します。ルートとなる型に `GenerateStructureSchema`、各経路の安定した ID に `StructureSchemaKey` を付けます。

{{code:model}}

モデルを C# 14 以降でビルドすると、[ソース生成器](../api/generator/)が静的拡張プロパティ `Service.StructureSchema` と `Service.StructureFields` を追加します。利用側では選択式と比較処理を書きます。どの版を読み込むか、ツリーをどう描くかはアプリが決めます。

## 自分のアプリに必要なパッケージを選ぶ {#packages}

比較には `Immutive.StructuralView` を使います。Core パッケージに生成器が付属します。モデルを別プロジェクトに置くときは、モデル側で生成器を使い、参照する側も同じ版で再ビルドしてください。`Immutive.StructuralView` とモデルの名前空間をインポートします。

<!-- next -->
自分のアプリでこの開発版を試す場合は、展開した `website/sample/Sample.props` の `ProjectReference` を参照し、モデル側のプロジェクトに合わせて相対パスを調整します。生成器の参照では `OutputItemType="Analyzer"` と `ReferenceOutputAssembly="false"` を保ちます。
<!-- /next -->

{{packages}}

<!-- validation -->
取込済みのモデルを検査するには、モデル側で [Validation](../api/structurevalidation/) を参照します。単項目には DataAnnotations、項目間の規則には静的な bool メソッドに `[StructureRule]` を使います。検証する公開メンバーをスキーマに含め、トリミング時にもメンバーのメタデータを保持してください。
<!-- /validation -->

<!-- editing -->
サンプルでは[下書きの検証と保存](../editing/)も試せます。比較だけを使う場合は `[GenerateStructureEdits]` と編集処理を省いてください。比較に UI パッケージは不要です。
<!-- /editing -->

## 生成されたプロパティが見つからないとき {#troubleshoot}

インストールした SDK と、プロジェクトの**対象フレームワーク**を確認します。.NET 8 のプロジェクトでは `net10.0` のライブラリを直接参照できません。モデル側のビルドで生成器の診断も確認してください。位置指定レコードのキー属性は `property:` に付けます。`field:` では非公開のバッキングフィールドに付くことがあります。

次は[並べ替え後も同じルートを追う方法](../selection/)か、[自分のアプリへの導入判断](../adoption/)に進みましょう。
