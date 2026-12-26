using System.Text.Json;
using System.Text.Json.Serialization;

namespace BusinessDataManagement;

// Both hosts re-check the order and rebuild stock allocations from the same stored JSON.
[JsonSerializable(typeof(Draft))]
internal sealed partial class Wire : JsonSerializerContext
{
    internal static string Encode(Order order) => JsonSerializer.Serialize(order.Edit(), Default.Draft);

    internal static Book Append(Book book, Catalog catalog, long version, long key, string data)
    {
        Draft? draft;
        try { draft = JsonSerializer.Deserialize(data, Default.Draft); }
        catch (JsonException e) { throw new InvalidDataException($"Invalid stored order {key}.", e); }
        if (draft == null || key > version || book.Add(catalog, key, draft, out var next) != null)
            throw new InvalidDataException($"Invalid stored order {key}.");
        return next;
    }
}
