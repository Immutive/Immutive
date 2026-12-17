# 選択の指定をデータベースの列に分けて保存する

[English](selection-parts.md) ・ [ガイド一覧](README.ja.md)

出荷 7 では 2 番目の梱包数量だけを、出荷 8 ではすべての梱包数量を画面に出します。次に画面を開いたとき、出荷の並びが変わっていても同じ指定で読みたいとします。

`Select` で指定した項目と要素は、`ExportSelection()` で `StructureSelectionParts` として取り出せます。選択を一つの JSON として保存する場合は、引き続き [`SaveSelection()` と `RestoreSelection(json)`](keys.ja.md#保存した選択を復元する) を使えます。

## 保存する列

保存先やテーブル名はアプリで決めます。設定一件を三つに分ける場合は、各テーブルに同じ設定 ID を持たせます。

| 単位 | 保存する列 | 順序 |
|---|---|---|
| 設定 | `Version`、ルートの `SchemaId` | 一件 |
| 選択した項目 | 選択番号、項目の `SchemaId` と `FieldId` | `Fields` の順。0 始まり |
| 繰り返しごとの指定 | 選択番号、深さ、繰り返しの `SchemaId` と `FieldId`、`Kind`、`Repetition`、`KeyPolicyId`、`Index`、キーの `CodecId`・`Version`・`Payload` | 各項目の `Elements` の順。最も外側の繰り返しが深さ 0 |

同じ項目を別々の要素で選べるので、項目 ID だけでは選択を区別できません。追加した項目の所属スキーマ ID はルートや繰り返しの所属スキーマ ID と異なることがあります。繰り返しを通らない項目の `Elements` は空です。

`Kind` はどの要素を選ぶか、`Repetition` と `KeyPolicyId` はどの規則で要素を照合するかを表します。全要素を選ぶときも照合規則を保存します。

| `StructureSelectionKind` | `Index` | `Key` |
|---|---|---|
| `All` | null | null |
| `ByIndex` | 選択前の 0 始まりの位置 | null |
| `ByKey` | null | キーの符号化方式、版、値の組。矩形配列の座標もこの形式 |

キーは元の型が整数でも `Payload` を文字列のまま保存します。例えば整数の 7 と文字列の「7」は `CodecId` が異なります。文字列の空白や大文字・小文字を変換せず、空文字と null を区別してください。整数と座標では、末尾の NUL、余分な先頭の 0、正の符号などが加わった場合に復元を拒否します。文字列キーでは NUL も値の一部です。キー規則 ID は未指定なら null です。両方で未指定の場合、復元時に関数の意味は検査できません。

### 2 件の指定を 4 件の要素指定に分ける

次の実行例では 2 件とも同じ数量の項目を選びます。選択番号と深さで要素指定を区別します。表では項目 ID など共通の列を省略しています。

| 選択番号 | 深さ | 繰り返し | `Kind` | `Repetition` | `Index` | キー（方式、版、値） |
|---|---|---|---|---|---|---|
| 0 | 0 | 出荷 | `ByKey` | `KeyedSequence` | null | `int32`、1、`"7"` |
| 0 | 1 | 梱包数量 | `ByIndex` | `Sequence` | 1 | null |
| 1 | 0 | 出荷 | `ByKey` | `KeyedSequence` | null | `int32`、1、`"8"` |
| 1 | 1 | 梱包数量 | `All` | `Sequence` | null | null |

出荷の順序が変わってもキーで同じ出荷をたどれます。出荷 7 の中で梱包を並べ替えた場合は、並べ替え後の 2 番目を取得します。

## 一件の設定を保存し、読み直す

[新規アプリ](package-usage.ja.md) の `Program.cs` に入れて実行できます。ここでは DB の項目と繰り返しの指定を二つの配列に分けます。実際の DB では、設定の版とルート ID も一緒に保存してください。選択番号と深さの重複や欠番、項目に対応しない指定は、アプリが読み込み時に確認します。キーの三列は、すべて値があるか、すべて null であることを DB の制約で確認できます。

```csharp
using System.Collections.Immutable;
using Immutive.StructuralView;

var schema = Dispatch.StructureSchema;
var shipments = Dispatch.StructureFields.Shipments;
var selected = schema.Select(
    shipments.ByKey(7).Quantities.ByIndex(1),
    shipments.ByKey(8).Quantities.All());

var saved = selected.ExportSelection();
var items = saved.Fields.Select((f, number) =>
    new Item(number, f.SchemaId, f.FieldId)).ToArray();
var elements = saved.Fields.SelectMany((f, number) =>
    f.Elements.Select((e, depth) => new Element(number, depth, e.SchemaId,
        e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId, e.Index,
        e.Key?.CodecId, e.Key?.Version, e.Key?.Payload))).ToArray();

// Rebuild one setting in selection order, from the outermost repeat inward.
// 設定一件分のデータを読み戻し、選択番号と深さの順で組み立てる。
var fields = items.OrderBy(i => i.Number).Select(i =>
    new StructureSelectionField(i.SchemaId, i.FieldId,
        elements.Where(e => e.Number == i.Number)
            .OrderBy(e => e.Depth).Select(e => e.ToSelector()).ToArray()));
var loaded = new StructureSelectionParts(saved.Version, saved.SchemaId, fields.ToArray());
var restored = schema.RestoreSelectionParts(loaded);

// Even after shipments move, the requests still yield 4, 10 and 20 in that order.
// 出荷の並びが変わっても、選択順に 4、10、20 を取得する。
var input = new Dispatch([new(8, [10, 20]), new(7, [3, 4])]);
foreach (var value in restored.Read(input).Values)
    Console.WriteLine($"指定 {value.SelectionIndex} の数量は {value.Value}");

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(ImmutableList<Shipment> Shipments);
internal sealed record Shipment([property: StructureSchemaKey] int Id, ImmutableList<int> Quantities);
internal sealed record Item(int Number, string SchemaId, string FieldId);
internal sealed record Element(int Number, int Depth, string SchemaId,
    string FieldId, StructureSelectionKind Kind, StructureRepeatKind Repetition,
    string? KeyPolicyId, int? Index, string? CodecId, int? KeyVersion, string? Payload)
{
    public StructureSelectionElement ToSelector() =>
        new(SchemaId, FieldId, Kind, Repetition, KeyPolicyId, Index,
            (CodecId, KeyVersion, Payload) switch
            {
                (null, null, null) => null,
                ({ } id, int version, { } payload) => new(id, version, payload),
                _ => throw new InvalidDataException("キーの保存列が一部欠けています。")
            });
}
```

```text
指定 0 の数量は 4
指定 1 の数量は 10
指定 1 の数量は 20
```

`SelectionIndex` が 1 の数量は 2 件あります。指定ごとにまとめるには[選択番号で結果を分ける例](keys.ja.md#取得件数が変わる指定を画面の行に戻す)を参照してください。

`StructureSelectionParts` と `StructureSelectionField` は受け取った一覧をコピーします。アプリが読み込み用の配列を使い回しても、組み立てた設定は変わりません。入力の出荷と梱包数量も不変に保ち、改訂時には新しい入力を渡します。

## 設定に不備があったら

`ExportSelection()` は `Select` の戻り値に対して、`RestoreSelectionParts` は選択前のスキーマに対して呼びます。逆にすると `InvalidOperationException` が発生します。`RestoreSelectionParts` は形式 2 を受け付けます。入力を読む前に形式の版、ルート ID、項目、繰り返しの順序、指定方法、照合規則、キーの型や版を検査します。条件関数を含む `Where` や `WhereDisplayValue`、標準の符号化方式がないキー、null キーは保存時に `NotSupportedException` になります。

一つでも復元できない指定があると、`StructureSelectionRestoreException.Errors` に各指定の最初の不備を保存順で返します。`SelectionIndex` は保存時の選択番号です。設定全体の不備では null になります。元の設定を保持し、該当する指定を直してから全体を復元してください。入力の辞書の比較器によって初めて一致するキーの重複は、実際に入力を読むときに検出します。

保存した JSON から移行するときは、現在の定義で `schema.RestoreSelection(json).ExportSelection()` を実行します。形式 1 の `ByKey` と `All` は照合規則を確認できないため、再選択が必要です。単価の単位や計算方法が変わり得る場合は [定義の比較](restart.ja.md) も行います。

## 検証する

[保存と復元のテスト](../tests/SelectionContracts/SelectionParts.cs) は格納順を逆にした場合、同じ項目の選択、辞書のキー、矩形配列の座標、照合規則の変更、不備の一括通知を調べます。[計測例](../benchmarks/StructuralView.Benchmarks/Restore.cs) の `export-parts` と `restore-parts` は、1、16、128 件の指定を部品に取り出す時間と復元する時間、割り当て量を測ります。DB との入出力は含みません。

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --restore
```
