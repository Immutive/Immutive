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
            module = await js.InvokeAsync<IJSObjectReference>("import", "./storage/client.mjs");
            var state = await module.InvokeAsync<string>("ready");
            if (state == "busy")
                throw new InvalidDataException("Orders are already open in another tab. Close it and reload.");
            if (state != "ready") throw new InvalidDataException(unavailable);

            // Avoid a single large UTF-16 payload on the UI thread. Products cannot be edited.
            var products = new Product[Catalog.Size];
            for (int offset = 0; offset < products.Length;)
            {
                var bytes = await module.InvokeAsync<byte[]>("products", offset + 1);
                var batch = JsonSerializer.Deserialize(bytes, StorageJson.Default.ProductArray);
                if (batch == null || batch.Length == 0 || batch.Length > products.Length - offset ||
                    batch.Any(p => p is not { Name: not null, Group: >= 0 and < 5, Price: >= 1 and <= 100000, OnHand: >= 0 and <= 100 }))
                    throw new InvalidDataException("Invalid stored catalogue.");
                batch.CopyTo(products, offset);
                offset += batch.Length;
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

[JsonSerializable(typeof(Product[]))]
[JsonSerializable(typeof(Snapshot))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
internal sealed partial class StorageJson : JsonSerializerContext;
