using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.Invariants;
using Interning;
using static Samples.Check;

namespace Samples;

internal static class Persistence
{
    public static void Verify(InterningContext c)
    {
        That(!JsonSerializer.IsReflectionEnabledByDefault);
        var options = new JsonSerializerOptions();
        var wire = options.WithInterning(c);
        That(options.Converters.Count == 0 && !options.IsReadOnly);
        Throws<NotSupportedException>(() => new JsonSerializerOptions
            { ReferenceHandler = ReferenceHandler.Preserve }.WithInterning(c));
        Throws<NotSupportedException>(() => new JsonSerializerOptions
            { Converters = { new JsonStringEnumConverter<DayOfWeek>() } }.WithInterning(c));
        That(wire.GetTypeInfo(typeof(List<object>)) == null);

        var selected = Selection.Create(c, "cm", 2);
        const string size = """{"Unit":"cm","Count":2}""";
        That(JsonSerializer.Serialize(selected, wire.Selection) == size);
        That(ReferenceEquals(selected, JsonSerializer.Deserialize(size, wire.Selection)));
        That(ReferenceEquals(selected.Size, c.Intern(Quantity.Create("cm", 2))));
        Rules.Open = false;
        Throws<InvariantException>(() => JsonSerializer.Deserialize(size, wire.Selection));
        Rules.Open = true;
        Throws<InvariantException>(() => JsonSerializer.Deserialize("""{"Unit":"cm","Count":-1}""", wire.Selection));
        Throws<JsonException>(() => JsonSerializer.Deserialize("""{"Unit":"cm"}""", wire.Selection));

        const string row = """{"Label":null,"Cost":{"Code":"USD","Amount":1.0,"Bias":0}}""";
        var bytes = Encoding.UTF8.GetBytes($"[{row},{row},{row.Replace("1.0", "1.00")},{row.Replace(":0", ":-0")},{row.Replace("null", "\"\"")}]");
        var plain = Catalog.Read(bytes);
        That(!ReferenceEquals(plain[0], plain[1]));
        var rows = Catalog.Restore(bytes, c);
        var after = Catalog.Read(bytes, after: c);
        That(ReferenceEquals(rows[0], rows[1]) && ReferenceEquals(rows[0].Cost, rows[4].Cost));
        That(rows.Distinct(ReferenceEqualityComparer.Instance).Count() == 4);
        That(rows.Select(x => x.Cost).Distinct(ReferenceEqualityComparer.Instance).Count() == 3);
        That(decimal.GetBits(rows[2].Cost.Amount).SequenceEqual(decimal.GetBits(1.00m)));
        That(BitConverter.DoubleToInt64Bits(rows[3].Cost.Bias) == long.MinValue);
        That(rows[0].Label is null && rows[4].Label == "");
        That(rows.Zip(after).All(pair => ReferenceEquals(pair.First, pair.Second)));
        That(ReferenceEquals(rows[0], Catalog.Restore(bytes, c)[0]));
        That(!ReferenceEquals(rows[0], Catalog.Restore(bytes, InterningContext.CreateStrong())[0]));
        That(ReferenceEquals(rows[0], c.Intern(Item.Create(null, Price.Create("USD", 1.0m, 0)))));
        var saved = JsonSerializer.SerializeToUtf8Bytes(rows, wire.ItemArray);
        That(!Encoding.UTF8.GetString(saved).Contains("$id"));
        That(rows.Zip(Catalog.Restore(saved, c)).All(p => ReferenceEquals(p.First, p.Second)));

        var shared = new ItemData { Label = null, Cost = new() { Code = "USD", Amount = 1.0m, Bias = 0 } };
        var aliases = Catalog.Write([shared, shared], true);
        var kept = Catalog.Read(aliases, true);
        That(ReferenceEquals(kept[0], kept[1]));
        Throws<JsonException>(() => Catalog.Restore(aliases, c));
        foreach (var bad in new[] { "{", "null", "[null]", "[{}]", """[{"$ref":"1"}]""",
            $"[{row.Replace("1.0", "null")}]", $"[{row.Replace("1.0", "\"1\"")}]",
            $"[{row.Replace("\"Label\"", "\"$type\"")}]", $"[{row.Replace("null", "null,\"Label\":null")}]" })
        {
            var invalid = Encoding.UTF8.GetBytes(bad);
            Throws<JsonException>(() => Catalog.Read(invalid));
            Throws<JsonException>(() => Catalog.Restore(invalid, c));
        }
        var mixed = Encoding.UTF8.GetBytes($"[{row.Replace("1.0", "-1")},{{}}]");
        var baseline = Throws<JsonException>(() => Catalog.Read(mixed));
        var during = Throws<JsonException>(() => Catalog.Restore(mixed, c));
        That(baseline.Path == "$[1]" && during.Path == baseline.Path);
        var trailing = Encoding.UTF8.GetBytes($"[{row.Replace("1.0", "-1")}] ?");
        Throws<JsonException>(() => Catalog.Read(trailing));
        Throws<JsonException>(() => Catalog.Restore(trailing, c));
        Throws<NotSupportedException>(() => new JsonSerializerOptions { MaxDepth = 1 }.WithInterning(c));
        Throws<NotSupportedException>(() => new JsonSerializerOptions { AllowTrailingCommas = true }.WithInterning(c));
        var negative = Encoding.UTF8.GetBytes($"[{row.Replace("1.0", "-1")}]");
        Throws<ArgumentException>(() => Catalog.Read(negative));
        Throws<ArgumentException>(() => Catalog.Restore(negative, c));

        var partial = InterningContext.CreateStrong();
        var invalidParent = Encoding.UTF8.GetBytes($"[{row.Replace("null", $"\"{new string('x', 65)}\"")}]");
        Throws<ArgumentException>(() => Catalog.Restore(invalidParent, partial));
        That(partial.Inspect<Price>().Entries == 1 && partial.Inspect<Item>().Entries == 0);
        That(Catalog.Restore(bytes, partial)[0].Cost.Code == "USD");
    }
}
