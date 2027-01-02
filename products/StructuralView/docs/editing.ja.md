# 元の値を保って編集し、保存前に検証する

[English](editing.md) ・ [ガイド一覧](README.ja.md)

元のモデルを保ったまま入力内容を編集し、保存前に差分を確認できます。[構築済みのモデルを検証](#構築済みのモデルを検証する)することもできます。

## 最初の変更を確かめる

公開 [Playground](https://immutive.github.io/Immutive/StructuralView/ja/playground/?tab=edit) では設定値の編集と保存の拒否を試せます。以下の荷物の例は[ローカルの編集サンプル](../site/Playground/EditingLab.razor)で操作します。`products/StructuralView` で次のコマンドを実行してください。

```sh
python -m pip install -r site/requirements.txt
python site/build.py --components
python -m http.server 8000 --bind 127.0.0.1 --directory artifacts/pages
```

ブラウザーで `http://127.0.0.1:8000/ja/playground/?edit=draft` を開きます。他の例では `?edit=draft` を表のクエリに置き換えてください。荷物 7 は単価 5、数量 1 です。保存済みの列を確認してください。

| 操作 | 下書きで起きること | 保存済みの小計 |
|---|---|---|
| 数量と単価を各 1 増やす | 単価 6 × 数量 2 で小計 12。2 項目に差分が出る | 5 |
| 数量を 0 にして Tab を押す | 整数には変換できるが、1～999 の規則に反して保存できない | 5 |
| 数量を 2 に直してメモリに保存する | 保存先が返した値が次の比較基準になり、差分が消える | 12 |

再読み込みすると最初の例に戻ります。上部の左矢印は直前の操作を取り消し、右矢印はその操作をやり直します。最初の一括変更は 1 操作です。生成フォームで項目の横にある丸い矢印は、その項目だけを保存値に戻します。

## パッケージを選ぶ

Validation とそれに依存するパッケージには [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) 以上が必要です。モデルのプロジェクトでは用途に合わせて 1 つ選び、UI は必要な場合だけ画面のプロジェクトに追加します。

| 目的 | パッケージ | 主な API |
|---|---|---|
| [構築済みの値を検証](#構築済みのモデルを検証する) | `Immutive.StructuralView.Validation` | `[GenerateStructureSchema("shipment")]`、`Validate`、`StructureValidationResult`、`StructureViolation` |
| [編集と検証](#同じキーを編集と比較に使う) | `Immutive.StructuralView.Editing` | `[GenerateStructureEdits]`、`BeginEdit`、`EditProblem`、`CommitAsync` |
| [Web フォーム](#入力や表示を変える)・[表](#複数の行を扱う) | `Immutive.StructuralView.Blazor` | `StructureEditor`、`EditorLayout<T>` |
| [Windows のフォームと表](#windows-で同じデータを共有する) | `Immutive.StructuralView.Wpf` または `Immutive.StructuralView.WinForms` | 各 UI の `StructureEditor`、`StructureGrid` |

モデルには `[GenerateStructureSchema("shipment")]` を付けます。編集する場合だけ `[GenerateStructureEdits]` を追加します。同じプロジェクトの [`DeliveryWindow`](../examples/EditingDomain/Shipment.cs) では、`[StructureRule]` を検出して検証コードを生成します。行の型を別のプロジェクトで定義している場合は、その型に [`[GenerateStructureValidation]`](design.ja.md#時間範囲を検証する) を付けて生成を指定できます。

## 構築済みのモデルを検証する

読み込んだデータに数量 0 の明細が含まれていたとします。[モデル](../examples/EditingDomain/Shipment.cs)の `Parcel.Quantity` には `Range` で 1～999 と指定しています。`Validate` を 1 回呼べば、編集セッションを開始せずに日英のメッセージを表示できます。

手元で試すには、リポジトリの main で .NET 10 のコンソールアプリを作り、[EditingDomain](../examples/EditingDomain/EditingDomain.csproj) をプロジェクト参照に追加します。このモデルは次の編集例と共用です。次の C# を `Program.cs` に貼り付け、`dotnet run` を実行します。

```csharp
using System.Globalization;
using EditingDomain;
using Immutive.StructuralView;

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var shipment = new Shipment(new(10, 20), [new(7, 5m, 1)], 5m, null);
var incoming = shipment with { Parcels = [shipment.Parcels[0] with { Quantity = 0 }] };
var result = Shipment.StructureSchema.Validate(incoming);
foreach (var issue in result.Issues)
{
    Console.WriteLine(issue.GetMessage(ja));
    Console.WriteLine(issue.GetMessage(en));
}
```

```text
数量は1～999の範囲で指定してください。
Quantity must be between 1 and 999.
```

**同じ違反を日英で表示する**　[配送モデル](../examples/EditingDomain/Shipment.cs)の型に `[StructureDisplayResource(typeof(ShipmentText))]` を指定します。全モデルの既定値には `[assembly: StructureDisplayResource(typeof(ShipmentText))]` を使い、例外だけ型に指定します。[既定言語](../examples/EditingDomain/ShipmentText.resx)と[日本語](../examples/EditingDomain/ShipmentText.ja.resx)のキーをそろえます。

| 対象 | リソースキー | 日本語の例 |
|---|---|---|
| 項目名 | `Parcel_Quantity` | 数量 |
| 単項目の属性 | `Parcel_Quantity_Range` | {0}は{1}～{2}の範囲で指定してください。 |
| 項目間のエラー・警告 | `DeliveryWindow_InvalidRange` | 終了は開始より後に指定してください |

`Range` の引数は項目名、下限、上限の順です。規則には `Code`（省略時はメソッド名）を使います。表示名のキーは `KeyPattern` や `StructureDisplayResourceKey` で変更できます。検証文言は型名・メンバー名・属性名（Attribute を除く）または型名・コードで検索します。DataAnnotations の明示的なリソース指定を優先します。該当する翻訳がなければ `Message` を表示します。

`GetMessage` は検証を再実行しません。項目別の `EditProblem` でも同じ操作ができます。フォーム (`?edit=form`)で終了を 10 にして言語を切り替えてください。保存ボタンなど標準 UI の翻訳には `StructureLabels.ResourceResolver` を指定します。保存のキーは `EditorLabels.Save` です。Blazor には `Labels` と `Language`、Windows のファクトリには `labels` と `language` を渡します。 [フォームの設定例](../site/Playground/GeneratedEditorDemo.razor)では、[共通のキー](../src/Inputs/EditorText.cs)を使い、数値の書式と UI 言語を別々に選べます。[検証メッセージの翻訳漏れ](display-defaults.ja.md)は `schema.GetMissingTranslations(ja, includeValidation: true)` で調べます。

**アプリが指定する訳を確認する。** 操作名やレポートの見出し、実行時に組み立てるメッセージのキーは、[検査するキー](../tests/EditingContracts/Program.cs)として `GetMissingTranslations` に追加します。たとえば、保存ボタンの訳は `EditorLabels.Save` です。画面に親言語 `ja` の訳が表示されても、`ja-JP` のファイルに訳がなければ検査で分かります。`EditorLabels.DraftChanges` に対してアプリが `null` を返すと、レポートには標準の表題が付きます。アプリが実行時に要求するキーは、スキーマだけでは特定できません。

## 同じキーを編集と比較に使う

先ほどの `Program.cs` に以降の C# を順に追記して、[Blazor 画面](../site/Playground/EditingDemo.razor)の操作を再現します。保存済みの `shipment` を起点に、荷物 7 の単価と数量を一括変更し、数量を 0 にしてから 2 に直します。`BeginEdit` は既定でモデルの規則を検証します。

```csharp
var edit = Shipment.StructureSchema.BeginEdit(shipment);
edit.EnableHistory(20);
edit.Batch(fields =>
{
    var row = fields.Parcels.ByKey(7);
    row.Quantity.Set(2);
    row.Price.Set(6m);
});

var quantity = edit.Fields.Parcels.ByKey(7).Quantity;
quantity.Set(0);
Console.WriteLine(edit.Validation!.Issues.Single().GetMessage(ja));
quantity.Set(2);
```

`ByKey(7)` は並べ替えても同じ荷物を指します。単価と数量だけを選んで比較すると、計算した小計を除いた差分は 2 件です。ここでは保存先の代わりに、渡された値をそのまま返す関数を使います。保存後も元の `shipment` の小計は 5 のままです。編集セッションの新しい基準値では 12 になります。

```csharp
if (!edit.HasInvalidInput && edit.Problems.Count == 0 &&
    edit.TryBuild(out var candidate, out _))
{
    var row = Shipment.StructureFields.Parcels.ByKey(7);
    var view = Shipment.StructureSchema.Select(row.Quantity, row.Price);
    Console.WriteLine(view.Compare(edit.Original, candidate).Changes.Count());

    if (await edit.CommitAsync((updated, _) => Task.FromResult<Shipment?>(updated)))
        Console.WriteLine($"{shipment.Parcels[0].Total} → {edit.Original.Parcels[0].Total}");
}
```

```text
数量は1～999の範囲で指定してください。
2
5 → 12
```

入力途中の検証を意図的に保留する場合だけ `BeginEdit(shipment, validation: false)` を指定し、検証を始める時点で `edit.EnableValidation()` を呼びます。画面の起動方法は[サイトのビルド手順](../site/README.ja.md)を参照してください。

## 保存を止める条件を決める

- **入力形式**　数量に `-` と入れると、入力文字列と直前の数値を別に保持します。数値に変換できない間は `HasInvalidInput` が true です。
- **業務規則**　数量の範囲はモデルの `Range` 属性で指定します。複数項目にまたがる規則は[開始と終了の例](../site/Scenarios/Case50.cs)で確認できます。[編集中と構築後の検証](design.ja.md#時間範囲を検証する)も参照してください。
- **外部の状態**　在庫や他の利用者の更新は、アプリが確認します。`TryBuild` が成功しても保存が許可されたとは限りません。[保存処理](design.ja.md#不変の出荷データを編集する)は `CommitAsync` に渡します。保存先が受理したモデルを返したときに基準が更新されます。

**単価の入力を直す。** 単価を `5m` から `6m` に変更し、`-` と入力してから `6.00` に直すと、入力エラーが消えます。既定の比較器では `6m` と `6.00m` は同じ値なので、`6` の直後に `6.00` を入力した場合と同じく下書きには `6m` が残ります。小数点以下の桁数も保存したい場合は、[`WithComparer`](../tests/EditingContracts/Program.cs) で両者を区別する比較器を指定します。

**ファイル保存に失敗したら再試行する。** [ファイルに保存する例](../examples/EditingStorage/ShipmentFile.cs)では `await edit.CommitAsync(store.SaveAsync)` を呼びます。アプリが同じディレクトリの別ファイルに書き終えてから、保存済みの JSON を置き換えます。書き込みに失敗しても下書きは残ります。[実行例](../tests/EditingContracts/ShipmentStorage.cs)では、編集した行が抽出条件から外れても、保存した荷物 1 万件を開き直すと元の順序で値を読めることを確認します。この例は書き手が 1 人の場合を扱います。複数人で共有する場合は、保存先で競合と権限を確認してください。

## 入力や表示を変える

| 試す操作 | 確認する結果 | C# と設計 |
|---|---|---|
| 入力部品を替える (`?edit=form`) | 単価に `1e-` と入力し、言語や部品を替えても入力途中の文字列が残る | [生成フォーム](design.ja.md#blazor-で編集画面を生成する) |
| 表から詳細を開く (`?edit=address`) | Tokyo · HQ の階を 2 から 4 にすると、要約が同じでも変更が 1 件残る | [グループ列](design.ja.md#グループ列から詳細を開く) |
| 数量を増やす (`?edit=address`) | 注文 7 の数量に `1x` と入力して Tab を押す。注文 8 の数量を 1 増やしてから元に戻しても、注文 7 の `1x` は残る。`2147483646` に直すと 1 回だけ加算でき、上限の `2147483647` でボタンが無効になる | [行ごとのボタン](../site/Playground/GeneratedEditorDemo.razor) |
| 合計を計算できる値に直す (`?edit=address`) | 注文をリセットし、注文 8 の単価に `79228162514264337593543950335` と入力する。数量が 2 なので「合計が範囲外です」と表示される。単価を `25` に直すと 2 件の合計は **60** になる | [注文の合計](../site/Playground/GeneratedEditorDemo.razor) |
| 比較基準を替える (`?edit=compare`) | 単価を 8 にして標準テンプレートと比べると差分が消える。保存値 5 との違いは残る | [比較処理](../site/Playground/ComparisonDemo.razor.cs) |
| 在庫を確認する (`?edit=draft`) | 在庫確認を有効にすると数量 12 は在庫不足、7 は保存可能。外部更新を再現すると保存が止まる | [非同期の検査](../site/Playground/EditingDemo.razor) |
| 保険と配送種別を変更する (`?edit=options`) | 変更確認で 2 項目を見比べられる | [画面の定義](../site/Playground/GeneratedEditorDemo.razor) |

## 複数の行を扱う

**削除を行ごとに取り消す**　荷物が 7、8、9 の順に並んでいるとき、7 と 8 を削除してから `Revert(8)` を呼ぶと、8、9 の順に戻ります。7 の削除は維持されます。続けて `Revert(7)` を呼ぶと、他に変更がなければ元の順序になり、`HasChanges` は `false` になります。

| 試す操作 | 確認する結果 | C# と設計 |
|---|---|---|
| 表に貼り付ける (`?edit=grid`) | 見本をコピーして Pen の単価に貼り付けると合計が 16 から 22 に変わる。初期状態で単価 8 と手数料 2 を同時に貼ると両方とも変わらない | [権限と一括更新](design.ja.md#抽出した表を編集する) |
| 倉庫別の小計を見る (`?edit=grid`) | 初期状態で Pen を複製し、権限・配送条件・絞り込みで「倉庫別」を選ぶ。倉庫 1 はどちらのページでも 3 件で小計 18。倉庫 2 を含む全体は 4 件で合計 22。商品名を Pen に絞ると 2 件で合計 12 になる | [全ページの集計](../site/Playground/ProductGrid.razor) |
| 倉庫の単価を訂正する (`?edit=grid`) | 「倉庫の行で商品表を編集する」を開き、倉庫 1 の商品 7 の単価を `79228162514264337593543950335` にすると合計が範囲外になる。単価を 25 に直すと単価の合計は 32 に戻る | [倉庫の親子表](../site/Playground/NestedEditorDemo.razor) |
| 保存を拒否して再試行する (`?edit=grid`) | 「倉庫の行で商品表を編集する」を開き、「倉庫ごとの手数料を検査」と下の表の「日本語」を選ぶ。倉庫 2 の商品表を開き、商品 9 の手数料を 28 にすると、同じ倉庫の商品 7 と 9 に違反が出る。27 に直して「保存を拒否する」を選び、保存する。保存済みは倉庫 1 だけで、倉庫 2 の表が下書きの 27 を保って開く。拒否を解除して両倉庫を保存する | [訂正と再保存](../site/Playground/NestedTotals.razor) |
| 表の表示設定を残す (`?edit=address`) | 単価に `>=15` の条件を指定する。表示設定を保存し、同じタブで再読み込みしてから復元すると、合計が 40 に戻る | [表の表示設定の保存と復元](grid-layout.ja.md) |
| 1 万行を絞り込む (`?edit=large`) | 単価 5001 以上を降順で表示し、先頭の単価を 31 に変更する。表から消えた荷物 10000 の数量を 1 増やすと小計は 62 になる | [行の追跡](design.ja.md#抽出した行を複数の画面で使う) |
| 荷物の小計を訂正する (`?edit=large`) | 荷物を読み込み、荷物 1 を追跡する。単価に `79228162514264337593543950335` と入力し、「数量を 1 増やす」を押す。数量が 2 になり、金額欄には「—」、追跡中の小計には「小計が範囲外です」と表示される。単価を `25` に直すと、どちらも **50** になる | [荷物の計算](../examples/EditingDomain/Shipment.cs) |
| 重複したコードを探す (`?edit=virtual`) | コード変更を許可し、先頭を P00002 にすると 2 行にエラーが出る。Box に直すと両方消える | [画面外の行](design.ja.md#画面外の行を編集する) |

荷物の小計が `decimal` の範囲を超えると、表は金額列の並べ替えと絞り込みを解除します。他の列の設定は残ります。単価か数量を直すと、金額列で再び並べ替えや絞り込みができます。

## Windows で同じデータを共有する

[Windows Playground](../examples/DesktopPlayground/Program.cs) で出荷データの単価 5 を WinForms で 12 に変更し、WPF で 5 に戻します。次に単価を 9 にして **Save shipment in memory** を押します。その後の変更は **Reset shipment** で 9 に戻せます。Windows で次のコマンドを実行します。自動検査には末尾に ` -- --check` を付けます。

```shell
dotnet run --project examples/DesktopPlayground -c Release
```

**2 行を貼り付ける。** 出荷の表から 2 行分の単価と数量を Excel にコピーし、1 行目を 12 と 3、2 行目を 8 と 4 に変えます。先頭の単価を起点に貼り付けると、両画面の金額が 36 と 32 になります。次に 13 と 5、9 と `x` を貼り付けます。4 セルとも直前の値が残ります。**Read-only price** と **Block price copying** の違いも確認できます。[Windows の表で範囲を編集する](design.ja.md#windows-の表で範囲を編集する)

**詳細を開く。** 注文の表で配送先を開いたまま **Address access** を変えます。`ReadOnly` では閲覧でき、`Disabled` では詳細が閉じます。`Hidden` では列も消えます。**Block site copying** を選ぶと要約から拠点が消えます。Blazor では `EditorLayout<T>.Tabs = false` にすると、親のセルを開いてその行に属する子表を直接編集できます。[Windows の検査](../examples/DesktopPlayground/Program.cs)では、倉庫と商品の両方のキーを使い、異なる倉庫にある同じ商品番号 7 を区別します。

**抽出条件から外れた荷物を追う。** **10,000 parcels** を開くと、単価が 9,950 を超える 50 件を降順で表示します。先ほどの正常な 2 行を先頭に貼り付けると、両画面から 2 行が外れます。**Price** タブで荷物 10000 の単価を 13 にします。**Reject save** を選んで **Save temporary file** を押し、保存を拒否されたらチェックを外して再試行します。単価を再び変更し、**Revert** を押すと 13 に戻ります。このウィンドウを閉じると一時ファイルは消えます。
