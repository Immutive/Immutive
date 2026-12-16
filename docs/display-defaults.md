# 見積書の表示を切り替え、翻訳の不足を調べる

[見積書の実行例](../tests/DisplayContracts/DisplayDefaults.cs) では、商品代、送料、税額を比較します。生成した `Estimate.StructureSchema` と `StructureSchema.From<Estimate>("estimate")` の両方で同じ属性を使います。

## 表示の既定値を決める

```csharp
[StructureSchemaMemberId("Net")]
[Display(Name = nameof(EstimateLabels.Estimate_Net), ResourceType = typeof(EstimateLabels))]
[DisplayFormat(DataFormatString = "{0:N2}")]
public decimal Amount { get; }
```

商品代のメンバー ID は `Net` です。日本語の表示名は `Estimate_Net` の訳である「商品代」、数値は小数点以下 2 桁です。税額には `[StructureDisplayOrder(-1)]` を付けて先頭に出します。

見積書の一部だけを見せる画面では、`decimal` 型をまとめて隠し、商品代と税額を表示に戻します。商品代では属性の表示名と書式を外し、税額では表示順だけを解除します。

```csharp
var style = new StructureStyle
{
    UICulture = CultureInfo.GetCultureInfo("ja-JP"),
    Culture = CultureInfo.InvariantCulture
};
var taxPath = StructurePath.Root.AppendMember(nameof(Estimate.Tax));
var compact = style.WithType<decimal>(new() { Hidden = true })
    .WithMember(Estimate.StructureFields.Amount,
        new() { Hidden = false, UseDefaultLabel = false, UseDefaultFormat = false })
    .WithPath(taxPath, new() { Hidden = false, ClearOrder = true });
var view = comparison.ForDisplay(compact);
```

| 変更後の画面 | 先頭 | 2 番目 | 3 番目 |
|---|---|---|---|
| `style` | 税額 140.00 | 商品代 1,200.00 | 送料 200 |
| `compact` | Net 1200 | 税額 140.00 | — |

型、メンバー、元の経路の順に指定が優先されます。表示設定は `ForDisplay` に渡します。送料を隠しても、`comparison.Changes` には商品代、送料、税額の 3 件がこの順で残ります。[表示だけで隠す場合の注意](display.md#送料を比較から外すか表示だけで隠すか)

## 入力を用意せずに翻訳を確認する

`nameof` でリソースのプロパティ名を確認できても、各言語のファイルに訳が揃っているかは別途確認が必要です。[フランス語](../tests/DisplayContracts/EstimateLabels.fr.resx) は検証のために商品代の訳だけを収録しています。`GetDisplayName(fr)` は送料と税額に [既定の英語](../tests/DisplayContracts/EstimateLabels.resx) を使います。

この例では、見積書の直下の項目について、アプリが「型名とメンバー ID を `_` でつなぐ」という規則を決めます。送料だけは共通のキー `Freight` を使います。各項目の `Display` に対応するプロパティを明示し、検査では `GetFields()` から必要なキーを列挙します。

```csharp
private static readonly ResourceManager ExactResources = new(typeof(EstimateLabels));

private static string Key(StructureFieldInfo field)
    => field.Id == Estimate.StructureFields.Shipping.Id ? nameof(EstimateLabels.Freight)
        : $"{nameof(Estimate)}_{field.MemberId}";

private static string[] MissingKeys(StructureSchema<Estimate> schema, CultureInfo language)
{
    var translations = ExactResources.GetResourceSet(language, createIfNotExists: true, tryParents: false);
    return schema.GetFields().Select(Key)
        .Where(key => string.IsNullOrWhiteSpace(translations?.GetString(key))).ToArray();
}
```

検査専用の `ResourceManager` を使い、指定言語のファイルだけを調べます。ファイルがない場合は全キーが、訳が空白の場合はそのキーが不足として返ります。

| 検査する言語 | 不足するキー |
|---|---|
| `CultureInfo.InvariantCulture` | なし |
| [`ja`](../tests/DisplayContracts/EstimateLabels.ja.resx) | なし |
| `fr` | `Freight`、`Estimate_Tax` |
| `ja-JP` | `Estimate_Net`、`Freight`、`Estimate_Tax` |

日本語の訳を `ja` で共用する場合は、検査対象に `ja` を指定します。表示には `ja-JP` を指定しても、親言語 `ja` の訳が使われます。

## 実行する

リポジトリのルートで次のコマンドを実行します。表示と翻訳の検査に加え、比較後に画面を切り替えても入力の取得回数が増えないことを確認します。

```sh
dotnet run --project tests/DisplayContracts -c Release -f net10.0
dotnet run --project tests/DisplayContracts -c Release -f net11.0
```
