using System.Globalization;
using EditingDomain;
using EditingStorage;
using Immutive.StructuralView.Editing;

internal static class ShipmentStorage
{
    internal static async Task Run()
    {
        var folder = Directory.CreateTempSubdirectory("shipment-");
        try { await CheckFile(Path.Combine(folder.FullName, "shipment.json")); }
        finally { folder.Delete(recursive: true); }
    }

    private static async Task CheckFile(string path)
    {
        static void Require(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException($"Shipment storage: {step}");
        }

        var initial = new Shipment(new(10, 20),
            [.. Enumerable.Range(1, 10000).Select(i => new Parcel(i, i, 1))], 1.2300m, "箱");
        var blocked = Directory.CreateDirectory(path + ".directory").FullName;
        try
        {
            await new ShipmentFile(blocked).SaveAsync(initial, CancellationToken.None);
            throw new InvalidOperationException("Expected replacement to fail.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Require(Directory.Exists(blocked) && !File.Exists(blocked + ".pending"), "clean up after failed move");
        }
        var store = new ShipmentFile(path);
        await store.SaveAsync(initial, CancellationToken.None);
        var original = await store.ReadAsync();
        var edit = Shipment.StructureSchema.BeginEdit(original);
        var visible = edit.RowView(f => f.Parcels, r => r.Price.Value, descending: true,
            filter: r => r.Price.Value >= 5001);
        var rows = visible.Rows();
        Require(rows.Count == 5000 && rows[0].Key == 10000 && rows[1].Key == 9999, "display order");

        // The first edit removes both rows from the query. Keep their keys for the detail view.
        // 抽出条件から外れる 2 行を、詳細ではキーで追い続ける。
        var access = new EditAccess(EditMode.Editable);
        var range = new EditRange(rows.Take(2).Select(r => new[] { r.Fields.Price.Bind(
            () => access, p => p.ToString(CultureInfo.InvariantCulture),
            s => (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n), n)) }));
        Require(edit.Paste(range, "31\n42") == PasteResult.Applied && visible.Rows()[0].Key == 9998, "paste");
        var detail = edit.Fields.Parcels.ByKey(10000);
        detail.Quantity.Set(2);
        Require(rows[0].Fields.Quantity.Value == 2 && detail.Price.Value == 31m, "shared detail");
        access = new(EditMode.ReadOnly);
        Require(edit.Paste(range, "8\n9") == PasteResult.Denied && range.Copy() == "31\r\n42", "read-only");
        access = new(EditMode.Editable);

        int writes = 0;
        Task<Shipment?> Persist(Shipment value, CancellationToken token)
        {
            writes++;
            return store.SaveAsync(value, token);
        }
        edit.Fields.Window.End.Set(5);
        Require(!await edit.CommitAsync(Persist) && writes == 0 && edit.HasChanges, "invalid draft");
        edit.Fields.Window.End.Set(20);

        // Competing file at the staging path. Never remove or truncate a file we did not create.
        // 他の処理が作った作業ファイルを上書きせず、失敗後も同じ下書きで再試行する。
        var pending = path + ".pending";
        await File.WriteAllTextAsync(pending, "occupied");
        try
        {
            await edit.CommitAsync(Persist);
            throw new InvalidOperationException("Expected an I/O failure.");
        }
        catch (IOException) when (File.Exists(pending)) { }
        Require(await File.ReadAllTextAsync(pending) == "occupied" && writes == 1 &&
            edit.HasChanges && !edit.IsSaving && ReferenceEquals(original, edit.Original) &&
            detail.Quantity.Value == 2 && range.Copy() == "31\r\n42" &&
            (await store.ReadAsync()).Parcels.SequenceEqual(initial.Parcels), "failed write");
        File.Delete(pending);
        Require(await edit.CommitAsync(Persist) && writes == 2 && !edit.HasChanges, "retry");
        Require(edit.Paste(range, "8\n9") == PasteResult.Stale && !edit.HasChanges, "stale view");
        edit.Fields.Parcels.ByKey(10000).Quantity.Set(3);
        edit.Revert();
        Require(!edit.HasChanges && edit.Fields.Parcels.ByKey(10000).Quantity.Value == 2 &&
            !await edit.CommitAsync(Persist) && writes == 2, "revert to saved state");

        var saved = await new ShipmentFile(path).ReadAsync();
        var expected = initial.Parcels.SetItem(9998, new(9999, 42, 1)).SetItem(9999, new(10000, 31, 2));
        Require(saved.Parcels.SequenceEqual(expected) && edit.Original.Parcels.SequenceEqual(expected) &&
            saved is { Window: { Start: 10, End: 20 }, Fee: 1.23m, Note: "箱" } &&
            original.Parcels.SequenceEqual(initial.Parcels) && !File.Exists(pending), "all rows in storage order");
        Console.WriteLine("Shipment file: 10000 rows, invalid draft, I/O failure, retry, revert, reopen OK");
    }
}
