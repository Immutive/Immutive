using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace BusinessDataManagement;

// This store lives for the lifetime of a standalone tab. The worker owns the only SQLite connection.
internal sealed class Store(IJSObjectReference client, Catalog catalog, string token)
{
    internal Catalog Catalog => catalog;
    private (Book, long) latest;

    internal static async Task<Store> OpenAsync(IJSRuntime js)
    {
        const string unavailable = "Cannot open local storage. Check permissions and reload.";
        IJSObjectReference? module = null;
        try
        {
            module = await js.InvokeAsync<IJSObjectReference>("import", "./storage/client.mjs?rows=2");
            var state = await module.InvokeAsync<string>("ready");
            if (state == "busy")
                throw new InvalidDataException("Orders are already open in another tab. Close it and reload.");
            if (state != "ready") throw new InvalidDataException(unavailable);

            // Avoid a single large UTF-16 payload on the UI thread. Products cannot be edited.
            var products = new Product[Catalog.Size];
            for (int offset = 0; offset < products.Length;)
            {
                var bytes = await module.InvokeAsync<byte[]>("products", offset + 1);
                offset = ReadProducts(bytes, products, offset);
            }

            var snapshot = await SnapshotAsync(module);
            var store = new Store(module, new(products), snapshot.Token);
            store.latest = store.Restore(snapshot);
            module = null; // Store now owns the module.
            return store;
        }
        catch (Exception error) when (Unavailable(error)) { throw new InvalidDataException(unavailable, error); }
        finally
        {
            // A bad order can fail validation after the worker already acquired the lock.
            if (module != null)
            {
                try { await module.InvokeVoidAsync("stop"); }
                catch (JSException) { }
                await module.DisposeAsync();
            }
        }
    }

    // The worker sends ordered [id, name, category, cents, stock] rows.
    private static int ReadProducts(ReadOnlySpan<byte> bytes, Product[] products, int offset)
    {
        static int Integer(ref Utf8JsonReader row, int min, int max)
        {
            if (row.Read() && row.TokenType == JsonTokenType.Number &&
                row.TryGetInt32(out int value) && value >= min && value <= max)
                return value;
            throw new InvalidDataException("Invalid stored catalogue.");
        }

        var reader = new Utf8JsonReader(bytes);
        int next = offset;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartArray)
        {
            if (next == products.Length) throw new InvalidDataException("Invalid stored catalogue.");
            int id = Integer(ref reader, next + 1, next + 1);
            if (!reader.Read() || reader.TokenType != JsonTokenType.String) throw new JsonException();
            string name;
            try { name = reader.GetString()!; }
            catch (InvalidOperationException error) { throw new JsonException("Invalid product name.", error); }
            int group = Integer(ref reader, 0, Catalog.Groups.Length - 1);
            int price = Integer(ref reader, 1, 100000);
            int stock = Integer(ref reader, 0, 100);
            if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new JsonException();
            products[next++] = new Product(id, name, group, price, stock);
        }
        if (next == offset || reader.TokenType != JsonTokenType.EndArray || reader.Read()) throw new JsonException();
        return next;
    }

    internal static bool Unavailable(Exception error) => error is JSException or JsonException or OperationCanceledException;
    internal (Book, long) Initial() => latest;
    internal async ValueTask<(Book, long)> ReloadAsync() => latest = Restore(await SnapshotAsync(client));

    private static async Task<Snapshot> SnapshotAsync(IJSObjectReference module)
    {
        var bytes = await module.InvokeAsync<byte[]>("snapshot");
        var result = JsonSerializer.Deserialize(bytes, StorageJson.Default.Snapshot);
        return result is { Token.Length: 32, Orders: not null } ? result : throw new InvalidDataException("Invalid stored database.");
    }

    // SQLite integers are signed 64-bit. Never round-trip these values as JavaScript numbers.
    private static long Number(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id : throw new InvalidDataException("Invalid stored identifier.");

    private (Book, long) Restore(Snapshot state)
    {
        if (state.Token != token) throw new InvalidDataException("Database replaced. Restart the app.");
        var version = Number(state.Version);
        var book = Book.Empty;
        foreach (var row in state.Orders)
        {
            if (row is not [string key, string data]) throw new InvalidDataException("Invalid stored order.");
            book = Wire.Append(book, Catalog, version, Number(key), data);
        }
        return (book, version);
    }

    internal ValueTask<bool> IsCurrentAsync(long version) =>
        client.InvokeAsync<bool>("current", token, version.ToString(CultureInfo.InvariantCulture));

    internal async ValueTask<bool> WriteAsync(long version, long key, Book next)
    {
        if (!await client.InvokeAsync<bool>("write", token, version.ToString(CultureInfo.InvariantCulture),
            key.ToString(CultureInfo.InvariantCulture), next.Orders.TryGetValue(key, out var order) ? Wire.Encode(order) : null)) return false;
        latest = (next, version + 1);
        return true;
    }
}

internal sealed record Snapshot(string Token, string Version, string[][] Orders);

[JsonSerializable(typeof(Snapshot))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
internal sealed partial class StorageJson : JsonSerializerContext;
