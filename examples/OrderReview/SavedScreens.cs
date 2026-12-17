using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.StructuralView;

namespace OrderExample;

internal sealed record OrderTotals(int Shipping, int Amount, int Percent);

[GenerateStructureSchema("parcels")]
internal sealed record Parcel(bool Remote, int Kilograms);

// このアプリの設定。料金表の数値は画面の定義に固定し、注文の税率は入力ごとに渡す。
// The screen fixes the tariff. Each order supplies its own tax rate.
internal sealed record Tariff(string Rule, int Version, int Local, int Remote, int PerKilogram);
internal sealed record SavedScreens(int Version, JsonElement OrderSelection, Tariff Tariff,
    JsonElement ParcelDefinition, JsonElement ParcelSelection)
{
    private static readonly StructureSchema<OrderTotals> Orders = StructureSchema.Define<OrderTotals>("totals-v1", b =>
    {
        b.Scalar("Shipping", order => order.Shipping);
        b.Scalar("Tax", order => order.Amount * (decimal)order.Percent / 100m);
    });

    private static StructureSchema<Parcel> BuildParcel(Tariff rate)
    {
        // 保存した ID と版から、アプリに組み込んだ規則だけを選ぶ。
        // The stored ID and version can select only rules registered by the application.
        if (rate is not { Rule: "area-weight", Version: 1 })
            throw new InvalidDataException("未登録の送料規則または版です。");
        if (rate.Local < 0 || rate.Remote < 0 || rate.PerKilogram < 0)
            throw new InvalidDataException("料金は 0 以上で指定してください。");

        var id = FormattableString.Invariant(
            $"{rate.Rule}/{rate.Version}/{rate.Local}/{rate.Remote}/{rate.PerKilogram}");
        return Parcel.StructureSchema.Extend(b => b.Scalar("Fee", parcel =>
            (parcel.Remote ? rate.Remote : rate.Local) + (long)parcel.Kilograms * rate.PerKilogram,
            contract: new(unitId: "JPY", calculationId: id)));
    }

    private static string TypeId(Type type) => type == typeof(int) ? "int32" :
        type == typeof(long) ? "int64" : type == typeof(bool) ? "bool" :
        throw new InvalidDataException("未登録の項目型です。");

    internal static SavedScreens Save(Tariff rate)
    {
        var order = Orders.Select(Orders.GetField<int>("Shipping"), Orders.GetField<decimal>("Tax"));
        var parcel = BuildParcel(rate);
        var fee = parcel.Select(parcel.GetField<long>("Fee"));
        return new(1, JsonElement.Parse(order.SaveSelection()), rate,
            JsonElement.Parse(parcel.ExportStructure(TypeId).ToJson()), JsonElement.Parse(fee.SaveSelection()));
    }

    internal (StructureSchema<OrderTotals> Orders, StructureSchema<Parcel> Parcels) Restore()
    {
        if (Version != 1) throw new InvalidDataException("未対応の画面設定です。");
        var parcel = BuildParcel(Tariff);
        var previous = StructureDefinitionSnapshot.FromJson(ParcelDefinition.GetRawText());
        if (previous.Compare(parcel.ExportStructure(TypeId)).Count != 0)
            throw new InvalidDataException("配送項目または料金表が変わりました。設定を見直してください。");

        return (Orders.RestoreSelection(OrderSelection.GetRawText()),
            parcel.RestoreSelection(ParcelSelection.GetRawText()));
    }

    internal string ToJson() => JsonSerializer.Serialize(this, ScreenJson.Default.SavedScreens);
    internal static SavedScreens FromJson(string json) => JsonSerializer.Deserialize(json, ScreenJson.Default.SavedScreens)
        ?? throw new InvalidDataException("画面設定がありません。");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SavedScreens))]
internal partial class ScreenJson : JsonSerializerContext;
