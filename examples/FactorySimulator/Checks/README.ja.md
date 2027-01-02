# 製品コードを変更しても同じ行を編集する

[English](README.md) · [工場の操作例](../README.ja.md)

**行に変更しないIDを付けると、辞書のキーを書き換えても編集先と元に戻す操作を追跡できます。** 工場で製品AをBに改名すると、充填速度と包装速度の両方が新しい製品を参照します。設備のID、速度の値、保存順はそのままです。

## 大文字と小文字だけを変える場合

[拠点ごとの料金表](RateCard.cs)では、北拠点は大文字小文字を区別せず、南拠点は区別します。両方にID 7と8の行があり、金額はいずれも10です。北の7番だけを編集します。

1. 北の7番のコードを `BASE` から `base` に変えると、保存されたキーの表記も変わります。南の7番は `BASE` のままです。
2. 北の8番も `base` にすると、同じ金額でも重複で構築に失敗します。入力は残り、原本は変わりません。南の `BASE` と `base` は共存できます。
3. 行を削除したとき、古い項目への書き込みは拒否されます。同じコードを再追加するときは未使用のIDを割り当てます。

## 変換と検証

[工場](../Model.cs)では設備をまたいで速度を編集するために、固定ID、設備ID、製品コード、速度を1行にします。[料金表](RateCard.cs)では拠点ごとに子のIDを解決します。どちらも元の順序を別に保持します。辞書の列挙順や金額の一致だけでは、編集する行を決められません。

- `ToRows` で順序の欠落・重複や未知のIDを拒否します。料金表ではキーと値の比較器を編集項目から除外し、`[StructureFactory]` で元の拠点から引き継ぎます。
- 料金表は入力時の検証を切り離し、`TryBuild` で拠点と全体の上限を検査し、成功した設定だけを `ToCard` で辞書に戻します。北を1増やし、南を1減らす一括変更は総額40を維持し、1回のUndoで元に戻ります。
- 上限 10 に対して料金が 10 なら、さらに `1e-28m` を加えると行順にかかわらず超過です。`decimal` で 10 からこの微小額を直接引くと残額が 10 に丸まるため、料金表では整数部と小数部を別々に管理します。9.9 と 0.1 なら上限と一致し、受理されます。
- 料金表は型付きの入力を扱います。工場で数値に変換できない入力は [Editor.cs](../Editor.cs) が保持し、他の設備を部分適用しても失いません。比較器のインスタンスはメモリ内での引継ぎに限ります。

## 検査を実行する

[起動手順](../README.ja.md)のSDKで `examples/FactorySimulator` から実行します。

```sh
dotnet run --project Checks -c Release
```

工場の検査に続いて料金表の往復、比較器、親の制約、取消、Undo/Redoを確認します。料金表は検査用の例で、ブラウザーの配信物には入りません。

<details>
<summary>公開済みの4製品で金額の判定と保存・復元を確かめる</summary>

.NET 10 のコンソールプロジェクトを別に作り、null 許容参照型と暗黙的な using を有効にします。[Model.cs](../Model.cs)、[Documents.cs](../Documents.cs)、[RateCard.cs](RateCard.cs) をコピーします。次の GitHub Releases から6パッケージをローカルの取得元に保存し、すべて参照します。

- [StructuralView 1.1.0](https://github.com/Immutive/Immutive/releases/tag/structuralview/v1.1.0) — `Immutive.StructuralView`, `Immutive.StructuralView.Validation`, `Immutive.StructuralView.Editing`
- [Immutive.Invariants 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0), [Immutive.Immutability 1.1.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.1.0), [Immutive.ValueCollections 1.1.3](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.3)

`Program.cs` を次の内容に置き換え、`dotnet run -c Release` を実行します。工場の速度を 100 から 105.00 に変更し、JSON から読み直しても小数点以下が2桁のままか確かめます。料金表では各金額の桁数をそろえて整数で加算し、上限判定の結果と照合します。

```cs
using FactorySimulator;

var original = Factory.Sample();
var edit = Draft.StructureSchema.BeginEdit(original);
edit.Fields.Rates.ByKey(1).Speed.Set(105.00m);
if (!edit.TryBuild(out var next, out _) || Factory.Validate(next).Count != 0 ||
    !Draft.StructureSchema.Compare(original, next).HasChanges || original.Rates[0].Speed != 100m)
    throw new InvalidOperationException("Edit failed");
var saved = Documents.Import(Documents.Export(next));
if (saved is null || Factory.Validate(saved).Count != 0 ||
    saved.Rates[0].Speed != 105m || saved.Rates[0].Speed.Scale != 2)
    throw new InvalidOperationException("Speed lost on reload");
RateCardExample.RateCardCheck.Run();
```

</details>

## 生成できる範囲

[#166 の生成器検査](https://github.com/Immutive/Immutive/issues/166)で、同じモデルの読み取りと編集を比較しました。`Rate` は速度を持つ行、`Row` は固定ID付きの行です。現行の生成器で確認した範囲を示します。

| プロパティ型 | 読み取り | 編集 |
|---|---|---|
| `IReadOnlyDictionary<string, decimal>`、`IReadOnlyDictionary<string, Rate>` | 成功 | SVGEN002 |
| `ValueDictionary<string, decimal>`、`ValueArray<Row>` | 成功 | SVGEN002 |
| `IReadOnlyList<IReadOnlyList<int>>`、`ImmutableArray<ImmutableArray<int>>` | 成功 | SVGEN002 |
| 親と子がそれぞれ固定キーを持つ名前付き行の一覧 | 成功 | 成功 |

固定IDを持つ行への変換を使うと、比較器、重複を拒否する時点、再追加時のID、保存順を用途に合わせて決められます。辞書を直接編集するAPIの追加は、これらの規則を保ちながら複数の用途で変換と検証の記述を減らせる場合に再検討します。
