using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using EditingDomain;

namespace EditingStorage;

// A single writer owns both paths. A leftover .pending file requires inspection after a crash.
// 書き手は 1 人。異常終了で .pending が残ったら、次の保存の前に内容を確認する。
internal sealed class ShipmentFile(string path)
{
    private sealed record Snapshot(int Start, int End, ImmutableArray<Parcel> Parcels, decimal Fee, string? Note);
    private static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };

    internal async Task<Shipment> ReadAsync(CancellationToken token = default)
    {
        await using var file = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<Snapshot>(file, Options, token)
            ?? throw new JsonException("Missing shipment.");
        return new Shipment(new(data.Start, data.End), data.Parcels, data.Fee, data.Note);
    }

    internal async Task<Shipment?> SaveAsync(Shipment value, CancellationToken token)
    {
        var next = new Snapshot(value.Window.Start, value.Window.End, value.Parcels, value.Fee, value.Note);
        var pending = path + ".pending";
        token.ThrowIfCancellationRequested();
        var file = File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (file)
                await JsonSerializer.SerializeAsync(file, next, Options, token);
            token.ThrowIfCancellationRequested();
            // Accept the candidate only after replacing the file in the same directory.
            // 同じディレクトリでファイルを置き換えた後に、保存した値を返す。
            File.Move(pending, path, overwrite: true);
            return value;
        }
        catch
        {
            File.Delete(pending);
            throw;
        }
    }
}
