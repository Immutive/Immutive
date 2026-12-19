# 元の値を保って編集し、保存前に検証する

[English](editing.md) ・ [ガイド一覧](README.ja.md)

**開発版**　[2 つの値を比較する](quick-start.ja.md)には、変更前と変更後が必要です。では、利用者がまだ入力している途中ならどうでしょう。入力欄を空にしたり、範囲外の数を入力したりしても、保存済みのオブジェクトは有効なままにしておきたいところです。

## 最初の変更を確かめる

[Playground で下書きを開く](https://immutive.github.io/StructuralView/ja/playground/?edit=draft)。荷物 7 は単価 5、数量 1 です。保存済みの列を見ながら操作してください。

| 操作 | 下書きで起きること | 保存済みの小計 |
|---|---|---|
| 数量と単価を各 1 増やす | 単価 6 × 数量 2 で小計 12。2 項目に差分が出る | 5 |
| 数量を 0 にして Tab を押す | 整数には変換できるが、1～999 の規則に反して保存できない | 5 |
| 数量を 2 に直してメモリに保存する | 保存先が返した値が次の比較基準になり、差分が消える | 12 |

再読み込みすると最初の例に戻ります。上部の左矢印は直前の操作を取り消し、右矢印はその操作をやり直します。最初の一括変更は 1 操作です。生成フォームで項目の横にある丸い矢印は、その項目だけを保存値に戻します。

## 同じキーを編集と比較に使う

[モデル](../examples/EditingDomain/Shipment.cs)に `GenerateStructureSchema` と `GenerateStructureEdits` を付けます。次は [Blazor 画面](../site/Playground/EditingDemo.razor)の操作を C# で再現する抜粋です。配布版 v0.4.0 には編集機能がないため、手元で同じモデルの動作を検査するには main のリポジトリで次のコマンドを実行します。画面の起動方法は[サイトのビルド手順](../site/README.ja.md)を参照してください。

```shell
dotnet run --project tests/EditingContracts -c Release -f net10.0
```

```csharp
var edit = Shipment.StructureSchema.BeginEdit(shipment);
edit.EnableHistory(20);
edit.EnableValidation();
edit.Batch(fields =>
{
    var row = fields.Parcels.ByKey(7);
    row.Quantity.Set(2);
    row.Price.Set(6m);
});
```

`ByKey(7)` は位置が変わっても同じ荷物を選びます。変更をまとめた単位と、比較する項目の数は別です。次の例では履歴が 1 操作、差分が 2 件です。小計は計算結果なので比較対象から外します。

```csharp
if (!edit.HasInvalidInput && edit.Problems.Count == 0 &&
    edit.TryBuild(out var candidate, out _))
{
    var row = Shipment.StructureFields.Parcels.ByKey(7);
    var view = Shipment.StructureSchema.Select(row.Quantity, row.Price);
    var changes = view.Compare(edit.Original, candidate).Changes;
    Console.WriteLine(changes.Count());
}
```

## 保存を止める条件を決める

- **入力形式**　数量に `-` と入れると、入力文字列と直前の数値を別に保持します。数値に変換できない間は `HasInvalidInput` が true です。
- **業務規則**　数量の範囲はモデルの `Range` 属性で指定します。複数項目にまたがる規則は[開始と終了の例](https://immutive.github.io/StructuralView/ja/playground/?case=50&value=33)で確認できます。[編集中と構築後の検証](design.ja.md#時間範囲を検証する)も参照してください。
- **外部の状態**　在庫や他の利用者の更新は、アプリが確認します。`TryBuild` が成功しても保存が許可されたとは限りません。[保存処理](design.ja.md#不変の出荷データを編集する)は `CommitAsync` に渡します。保存先が受理したモデルを返したときに基準が更新されます。

## 入力や表示を変える

[生成した出荷編集画面](design.ja.md)で単価に 1e- を入力し、言語・配置・入力部品を変更します。未完成の入力を保持したまま、エラー一覧から対象へ移動できます。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=form)

[配送先のグループ列](design.ja.md#グループ列から詳細を開く)で Tokyo · HQ を開き、階を 2 から 4 に変更します。要約の市区と拠点が同じでも変更が 1 件表示されます。注文 7 を末尾に移動しても、開いているのは注文 7 の配送先です。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=address)

[編集項目を保存して下書きを比較](../site/Playground/ComparisonDemo.razor)で管理者を選び、お気に入りに保存します。タブには荷物 7 の項目指定だけを保存します。入門に切り替えて送料を削除するか単価の閲覧を禁止すると、復元時に理由を示して現在の画面を維持します。制限を解除し、お気に入りを復元します。単価を 5 から 8 に変えて標準テンプレートと比較すると差分は消えますが、変更は保存できます。保存後に編集開始時と比較すると再び差が表示されます。[選択・権限・比較のコード](../site/Playground/ComparisonDemo.razor.cs) [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=compare)

[出荷明細](../site/Playground/EditingDemo.razor)で単価と数量を一括更新し、1 回の「元に戻す」で両方が復元されることを確認します。在庫確認を有効にして数量 12 を検証すると在庫不足、7 なら保存可能です。外部更新を再現すると入力は 7 のまま保存が止まり、変更を破棄して再読込すると 4 になります。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=draft)

## 複数の行を扱う

[編集を試す](https://immutive.github.io/StructuralView/ja/playground/?edit=grid)で「見本をコピー」を押し、Pen の単価をクリックして Ctrl+V を押します。合計は 16 から 22 に変わります。更新した 4 セルをドラッグまたは Shift＋矢印で選択し、Ctrl+C でコピーすると、Excel に 2 行 2 列で貼り付けられます。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=grid)

Playground で[抽出した表を編集](design.ja.md)できます。先頭の商品に 8 と 2 を貼り付けると両方のセルが元のまま残ります。7 と 2 で再試行すると詳細と合計が連動します。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=grid)

[全ページの抽出結果を共有](design.ja.md#抽出した行を複数の画面で使う)します。単価の高い順に並べ、注文 8 と 7 の単価に 5 と 30 を貼り付けると、注文 7 が先頭に移り、合計は 40 になります。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=address)

[荷物 1 万件の例](../site/Playground/GeneratedEditorDemo.razor)で「単価 5001 以上を降順で表示」を選び、先頭 2 行の単価に 31 と 42 を貼り付けます。両方とも表から外れます。追跡中の荷物 10000 の数量を 1 増やすと小計は 62 です。読み取り専用にすると、表と追跡欄の編集、保存が止まります。解除後、変更確認で 3 件の変更を確認し、レポートを出力できます。保存失敗の再現を解除して再試行すると、次の取消で小計が 62 に戻ります。保存先はページ内のメモリです。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=large)

[仮想化した商品表](../site/Playground/VirtualCatalog.razor)でコード変更を許可し、P00001 を P00002 に変更すると両方の行がエラーになります。Box に直し、先頭と末尾を選択すると画面外の行もコピーできます。先頭だけを選んで入れ替えると Box は ID 10001 に移り、以前の選択は解除されます。[業務キーと合計の更新](../examples/EditingDomain/CatalogEditor.cs) [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=virtual)

## Windows で同じデータを共有する

ビルドせずに試すには、[Windows Playground の実行一覧](https://github.com/Immutive/StructuralView/actions/workflows/desktop-playground.yml?query=branch%3Amain)で main の成功した実行を開きます。GitHub にサインインして Artifacts から `StructuralView-DesktopPlayground-win-x64` をダウンロードし、ZIP をすべて展開して `DesktopPlayground.exe` を起動してください。Windows x64 用の .NET ランタイムを同梱しています。左右の画面で同じデータを編集でき、保存先はアプリのメモリです。検証したコミットは `BUILD.txt` で確認できます。保持期間は14日です。期限切れの場合は書き込み権限のある人が Run workflow で main を選び、再作成できます。 [画面を開く](https://immutive.github.io/StructuralView/ja/playground/?edit=local)

[Windows Playground](../examples/DesktopPlayground/Program.cs) は出荷データの単価 5 を WinForms で 12 に変更し、WPF で 5 に戻します。プログラムから 9 に変更して保存すると、次の取消では 9 に戻ります。Windows で次のコマンドを実行します。自動検査には末尾に ` -- --check` を付けます。

```shell
dotnet run --project examples/DesktopPlayground -c Release
```

Windows の検査では、荷物 1 万件から 50 件を抽出します。別タブで最後の荷物の単価を 1 にすると両方の表から外れますが、WPF のスライダーは同じ荷物を編集できます。ネストした商品には両環境のフォームを使い、同じ商品番号 7 を倉庫と商品のキーで区別します。

同じ例で単価と数量を 2 行分選択します。WPF から 12 と 3、8 と 4 を貼り付けると、WinForms の先頭行の金額は 36 になります。最後の 4 を x に変えて貼り付けると、どのセルも更新されません。[Windows の表で範囲を編集する](design.ja.md#windows-の表で範囲を編集する)
