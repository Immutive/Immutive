using System.Text.Json;
using System.Text.Json.Serialization;
using Interning;

namespace Samples;

internal sealed class PriceData
{
    [JsonRequired] public string Code { get; set; } = null!;
    [JsonRequired] public decimal Amount { get; set; }
    [JsonRequired] public double Bias { get; set; }
}

internal sealed class ItemData
{
    [JsonRequired] public string? Label { get; set; }
    [JsonRequired] public PriceData Cost { get; set; } = null!;
}

internal sealed class SizeData
{
    [JsonRequired] public string Unit { get; set; } = null!;
    [JsonRequired] public int Count { get; set; }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ItemData[]))]
[JsonSerializable(typeof(SizeData))]
[JsonSerializable(typeof(Item[]))]
[JsonSerializable(typeof(Selection))]
internal sealed partial class Wire : JsonSerializerContext;

internal static class Catalog
{
    // This adapter has a fixed wire contract. Never override a user converter silently.
    internal static Wire WithInterning(this JsonSerializerOptions options, InterningContext c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var defaults = Plain.Options;
        if (options.MaxDepth != 0 || options.AllowTrailingCommas || options.ReadCommentHandling != JsonCommentHandling.Disallow ||
            options.RespectNullableAnnotations != defaults.RespectNullableAnnotations ||
            options.RespectRequiredConstructorParameters != defaults.RespectRequiredConstructorParameters ||
            options.IncludeFields || options.IgnoreReadOnlyFields || options.IgnoreReadOnlyProperties ||
            options.DefaultIgnoreCondition != JsonIgnoreCondition.Never || options.PreferredObjectCreationHandling != JsonObjectCreationHandling.Replace ||
            options.ReferenceHandler != null || options.Converters.Count != 0 || options.TypeInfoResolver != null ||
            options.PropertyNamingPolicy != null || options.PropertyNameCaseInsensitive ||
            options.NumberHandling != JsonNumberHandling.Strict || options.IsReadOnly)
            throw new NotSupportedException("Use fresh value-format options");
        var local = new JsonSerializerOptions(options);
        local.Converters.Add(new Items(c));
        local.Converters.Add(new Selections(c));
        return new Wire(local);
    }

    private static readonly Wire Plain = Schema(false);
    private static readonly Wire Preserving = Schema(true);

    private static Wire Schema(bool preserve) => new(new JsonSerializerOptions
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        ReferenceHandler = preserve ? ReferenceHandler.Preserve : null
    });

    internal static byte[] Write(ItemData[] data, bool preserve = false) =>
        JsonSerializer.SerializeToUtf8Bytes(data, (preserve ? Preserving : Plain).ItemDataArray);

    // ReferenceHandler.Preserve is a separate control. Keep actual aliases through projection.
    internal static Item[] Read(byte[] bytes, bool preserve = false, InterningContext? after = null)
    {
        if (preserve && after != null) throw new NotSupportedException();
        var data = JsonSerializer.Deserialize(bytes, (preserve ? Preserving : Plain).ItemDataArray) ?? throw new JsonException();
        Dictionary<ItemData, Item>? items = preserve ? new(ReferenceEqualityComparer.Instance) : null;
        Dictionary<PriceData, Price>? prices = preserve ? new(ReferenceEqualityComparer.Instance) : null;
        var result = new Item[data.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var row = data[i] ?? throw new JsonException();
            var p = row.Cost ?? throw new JsonException();
            if (items != null && items.TryGetValue(row, out var previous)) { result[i] = previous; continue; }
            if (prices == null || !prices.TryGetValue(p, out var price))
            {
                price = Price.Create(p.Code, p.Amount, p.Bias);
                prices?.Add(p, price);
            }
            var item = Item.Create(row.Label, price);
            items?.Add(row, item);
            result[i] = after == null ? item : after.Intern(item);
        }
        return result;
    }

    internal static Item[] Restore(byte[] bytes, InterningContext c) =>
        JsonSerializer.Deserialize(bytes, new JsonSerializerOptions().WithInterning(c).ItemArray) ?? throw new JsonException();

    // The baseline decodes the entire document before applying domain validation.
    // An element converter would change which exception wins for a malformed later row.
    private sealed class Items(InterningContext c) : JsonConverter<Item[]>
    {
        public override bool HandleNull => true;
        public override Item[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var data = JsonSerializer.Deserialize(ref reader, Plain.ItemDataArray) ?? throw new JsonException();
            CheckEnd(reader);
            var result = new Item[data.Length];
            for (int i = 0; i < data.Length; ++i)
            {
                var row = data[i] ?? throw new JsonException();
                var p = row.Cost ?? throw new JsonException();
                result[i] = Item.CreateInterned(c, row.Label, Price.CreateInterned(c, p.Code, p.Amount, p.Bias));
            }
            return result;
        }
        public override void Write(Utf8JsonWriter writer, Item[] values, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(values);
            writer.WriteStartArray();
            foreach (var value in values)
            {
                ArgumentNullException.ThrowIfNull(value);
                JsonSerializer.Serialize(writer, new ItemData
                {
                    Label = value.Label,
                    Cost = new() { Code = value.Cost.Code, Amount = value.Cost.Amount, Bias = value.Cost.Bias }
                }, Plain.ItemData);
            }
            writer.WriteEndArray();
        }
    }

    // Check trailing data with a copy, leaving the converter's cursor on the end token.
    private static void CheckEnd(Utf8JsonReader cursor)
    {
        if (cursor.CurrentDepth != 0 || !cursor.IsFinalBlock || cursor.Read()) throw new JsonException();
    }

    private sealed class Selections(InterningContext c) : JsonConverter<Selection>
    {
        public override bool HandleNull => true;
        public override Selection Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var size = JsonSerializer.Deserialize(ref reader, Plain.SizeData) ?? throw new JsonException();
            CheckEnd(reader);
            return Selection.Create(c, size.Unit, size.Count);
        }
        public override void Write(Utf8JsonWriter writer, Selection value, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(value);
            JsonSerializer.Serialize(writer, new SizeData
            {
                Unit = value.Size.Unit, Count = value.Size.Count
            }, Plain.SizeData);
        }
    }
}
