using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class SelectionParts
{
    // 設定一件分の列。保存順と階層の深さはどちらも 0 始まり。
    // Columns for a single setting. Both the saved order and nesting depth are zero-based.
    private sealed record Item(int Number, string SchemaId, string FieldId);
    private sealed record Element(int Number, int Depth, string SchemaId, string FieldId,
        StructureSelectionKind Kind, StructureRepeatKind Repetition, string? KeyPolicyId,
        int? Index, string? CodecId, int? KeyVersion, string? Payload);

    internal static void Check()
    {
        var schema = Dispatch.StructureSchema;
        var shipments = Dispatch.StructureFields.Shipments;
        var chosen = schema.Select(
            shipments.ByKey(7).Packing.Quantities.ByIndex(1),
            shipments.ByKey(8).Packing.Quantities.All());

        // Compare the nested selectors with the JSON from v0.3.0, including explicit nulls.
        // v0.3.0 の入れ子の要素指定と、明示された null も含めて照合する。
        using var document = System.Text.Json.JsonDocument.Parse(chosen.SaveSelection());
        var selections = document.RootElement.GetProperty("selection").GetProperty("selections");
        const string scope =
            """{"scope":{"catalogId":{"value":"dispatch"},"fieldId":{"value":"auto:m:Shipments/e/m:Packing/m:Quantities"}}""";
        Verify(selections[0].GetProperty("elementSelectors")[1].GetRawText() == scope +
            ""","kind":2,"match":{"kind":1,"keyPolicyId":null},"index":1,"key":null}""");
        Verify(selections[1].GetProperty("elementSelectors")[1].GetRawText() == scope +
            ""","kind":1,"match":{"kind":1,"keyPolicyId":null},"index":null,"key":null}""");

        var parts = chosen.ExportSelection();
        Verify(parts is { Version: 2, SchemaId: "dispatch" });
        Verify(parts.Fields[0].Elements is [
            { Kind: StructureSelectionKind.ByKey, Repetition: StructureRepeatKind.KeyedSequence,
                Key: { CodecId: "int32", Version: 1, Payload: "7" }, Index: null },
            { Kind: StructureSelectionKind.ByIndex, Repetition: StructureRepeatKind.Sequence,
                Key: null, Index: 1 }]);
        Verify(parts.Fields[1].Elements[1] is { Kind: StructureSelectionKind.All, Key: null, Index: null });

        // 分割して別々に保存し、物理的な格納順に依存せずに読み直す。
        // Store the parts separately and restore them independently of physical storage order.
        var items = parts.Fields.Select((f, number) => new Item(number, f.SchemaId, f.FieldId)).Reverse().ToArray();
        var elements = parts.Fields.SelectMany((f, number) => f.Elements.Select((e, depth) =>
            new Element(number, depth, e.SchemaId, e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId, e.Index,
                e.Key?.CodecId, e.Key?.Version, e.Key?.Payload))).Reverse().ToArray();
        var loaded = new StructureSelectionParts(parts.Version, parts.SchemaId,
            items.OrderBy(i => i.Number).Select(i => new StructureSelectionField(i.SchemaId, i.FieldId,
                elements.Where(e => e.Number == i.Number).OrderBy(e => e.Depth).Select(e =>
                    new StructureSelectionElement(e.SchemaId, e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId,
                        e.Index, (e.CodecId, e.KeyVersion, e.Payload) switch
                        {
                            (null, null, null) => null,
                            ({ } id, int version, { } payload) => new(id, version, payload),
                            _ => throw new InvalidDataException("キーの保存列が一部欠けています。")
                        })).ToArray())).ToArray());

        var restored = StructureSchema.From<Dispatch>("dispatch").RestoreSelectionParts(loaded);
        Dispatch input = new([new(8, new([10, 20])), new(7, new([3, 4]))]);
        Verify(restored.Read(input).Values.Select(v => (v.SelectionIndex, v.Value))
            .SequenceEqual([(0, 4), (1, 10), (1, 20)]));
        Verify(restored.SaveSelection() == chosen.SaveSelection());

        // コンストラクターに渡した配列を後で書き換えても設定は変わらない。
        // Changing the array after construction must leave the settings intact.
        var first = parts.Fields[0];
        var copy = first.Elements.ToArray();
        StructureSelectionField[] fields = [new(first.SchemaId, first.FieldId, copy), parts.Fields[1]];
        var snapshot = new StructureSelectionParts(parts.Version, parts.SchemaId, fields);
        copy[1] = copy[0];
        fields[0] = fields[1];
        Reject<NotSupportedException>(() => ((IList<StructureSelectionField>)snapshot.Fields)[0] = fields[0]);
        Reject<NotSupportedException>(() => ((IList<StructureSelectionElement>)snapshot.Fields[0].Elements)[1] = copy[0]);
        Verify(schema.RestoreSelectionParts(snapshot).SaveSelection() == chosen.SaveSelection());
        Reject<InvalidOperationException>(() => schema.ExportSelection());
        Reject<InvalidOperationException>(() => chosen.RestoreSelectionParts(parts));
        Reject<NotSupportedException>(() => schema.Select(
            shipments.ByKey(7).Packing.Quantities.Where(q => q > 3)).ExportSelection());

        Reject<NotSupportedException>(() => schema.Select(
            shipments.ByKey(7).Packing.Quantities.WhereDisplayValue(new(), s => s == "4")).ExportSelection());

        CheckBroken(schema, parts);
        CheckRules();
        CheckInteger(7, "7\0", "007", "+7", "-0");
        CheckInteger(byte.MaxValue);
        CheckInteger(sbyte.MinValue);
        CheckInteger(short.MinValue);
        CheckInteger(ushort.MaxValue);
        CheckInteger(int.MinValue);
        CheckInteger(uint.MaxValue);
        CheckInteger(long.MinValue);
        CheckInteger(ulong.MaxValue);
        CheckOtherKeys();
        UseCase.Verified(24);
    }

    private static void CheckBroken(StructureSchema<Dispatch> schema, StructureSelectionParts parts)
    {
        var field = parts.Fields[0];
        var outer = field.Elements[0];
        var inner = field.Elements[1];
        StructureSelectionField With(params StructureSelectionElement[] elements)
            => new(field.SchemaId, field.FieldId, elements);
        StructureSelectionParts Save(params StructureSelectionField[] fields)
            => new(parts.Version, parts.SchemaId, fields);
        StructureSelectionField[] fields = [
            new(" ", "missing", []), field, With(inner, outer),
            With(outer with { Kind = (StructureSelectionKind)42 }, inner), field,
            With(outer with { Repetition = (StructureRepeatKind)(-1) }, inner),
            With(outer with { Key = outer.Key! with { CodecId = "string" } }, inner),
            With(outer with { Key = outer.Key! with { Version = 2 } }, inner),
            With(outer with { Key = outer.Key! with { Payload = "99999999999" } }, inner),
            With(outer with { KeyPolicyId = "other" }, inner),
            With(outer with { Repetition = StructureRepeatKind.Set }, inner),
            With(outer with { Key = null }, inner), With(outer with { Index = 7 }, inner),
            With(outer with { Key = outer.Key! with { Payload = null! } }, inner),
            With(outer with { FieldId = "" }, inner),
            With(outer, inner with { Index = -1 }), With(outer, inner with { Kind = StructureSelectionKind.All }),
            With(outer), With(outer, null!), null!, new("dispatch", "gone", [])];
        var errors = Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(Save(fields))).Errors;
        Verify(errors.Select(e => e.SelectionIndex).SequenceEqual(
            Enumerable.Range(0, fields.Length).Where(i => i != 1).Cast<int?>()));
        foreach (var error in errors)
        {
            var saved = fields[error.SelectionIndex!.Value];
            Verify((error.SchemaId, error.FieldId) == (saved?.SchemaId, saved?.FieldId));
            Verify(!string.IsNullOrWhiteSpace(error.Message));
        }
        foreach (var invalid in new StructureSelectionParts[] {
            new(99, parts.SchemaId, parts.Fields), new(parts.Version, "other", parts.Fields), Save() })
            Verify(Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(invalid))
                .Errors is [{ SelectionIndex: null }]);
        Verify(Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(Save(null!, null!)))
            .Errors is [{ SelectionIndex: 0 }, { SelectionIndex: 1 }]);
    }

    private static void CheckRules()
    {
        int reads = 0;
        var line = StructureSchema.Define<Shipment>("shipment", b => b.Scalar("Id", x => x.Id));
        var direct = line.Select(line.GetField<int>("Id")).ExportSelection();
        Verify(direct.Fields.Single().Elements.Count == 0 &&
            line.RestoreSelectionParts(direct).Read(new(5, new([]))).Values.Single().Value is 5);
        StructureSchema<Dispatch> Define(string policy)
        {
            var schema = StructureSchema.Define<Dispatch>("dispatch", b =>
                b.Repeat("Shipments", d => { reads++; return d.Shipments; }, x => x.Id, line, policyId: policy));
            return schema.Extend(schema.GetRepeat<Shipment>("Shipments"), "pricing",
                b => b.Scalar("Fee", s => s.Id * 100));
        }
        var original = Define("v1");
        var repeat = original.GetRepeat<Shipment>("Shipments");
        var fee = repeat.Element.GetField<int>("Fee");
        var selected = original.Select(repeat.All().Get(fee));
        var parts = selected.ExportSelection();
        Verify(parts.Fields is [{ SchemaId: "pricing", Elements: [
            { SchemaId: "dispatch", KeyPolicyId: "v1", Kind: StructureSelectionKind.All }] }]);
        Verify(Reject<StructureSelectionRestoreException>(() => Define("v2").RestoreSelectionParts(parts))
            .Errors is [{ SelectionIndex: 0, SchemaId: "pricing" }]);
        var restored = Define("v1").RestoreSelectionParts(parts);
        Verify(reads == 0 && restored.SaveSelection() == selected.SaveSelection());
        Verify(restored.Read(new([new(7, new([]))])).Values.Single().Value is 700 && reads == 1);
    }

    private static void CheckInteger<TKey>(TKey key, params string[] malformed) where TKey : notnull
    {
        var schema = StructureSchema.Define<Dictionary<TKey, int>>("inventory", b =>
            b.DictionaryValues<Dictionary<TKey, int>, TKey, int>("Items", d => d));
        var keys = schema.GetRepeat<int>("Items");
        var selected = schema.Select(keys.Key(key));
        var saved = selected.ExportSelection();
        var json = selected.SaveSelection();
        Verify(schema.RestoreSelection(json).SaveSelection() == json);
        Verify(schema.RestoreSelectionParts(saved).SaveSelection() == json);
        Verify(Equals(schema.RestoreSelectionParts(saved).Read(new() { [key] = 1 }).Values.Single().Value, key));
        RejectPayloads(schema, selected, malformed.Length != 0 ? malformed :
            [saved.Fields.Single().Elements.Single().Key!.Payload + "\0"]);
    }

    // 保存データの破損を再現する。JSON と各列のどちらも、別の指定に黙って変換しない。
    // Corrupt the stored data. Both JSON and separate columns must reject a silent change of selection.
    private static void RejectPayloads<T>(StructureSchema<T> schema, StructureSchema<T> selected, params string[] payloads)
    {
        var saved = selected.ExportSelection();
        var field = saved.Fields.Single();
        var element = field.Elements.Single();
        var json = System.Text.Json.Nodes.JsonNode.Parse(selected.SaveSelection())!;
        foreach (var payload in payloads)
        {
            var invalid = element with { Key = element.Key! with { Payload = payload } };
            var parts = new StructureSelectionParts(saved.Version, saved.SchemaId,
                [new(field.SchemaId, field.FieldId, [invalid])]);
            Verify(Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(parts))
                .Errors is [{ SelectionIndex: 0 }]);
            json["selection"]!["selections"]![0]!["elementSelectors"]![0]!["key"]!["payload"] = payload;
            Verify(Reject<StructureSelectionRestoreException>(() => schema.RestoreSelection(json.ToJsonString()))
                .Errors is [{ SelectionIndex: 0 }]);
        }
    }

    private static void CheckOtherKeys()
    {
        var map = StructureSchema.From<Names>("names");
        var keys = map.GetRepeat<string>("Values");
        var parts = map.Select(keys.Key("商品/ A ")).ExportSelection();
        Verify(parts.Fields.Single().Elements is [
            { Repetition: StructureRepeatKind.Map, Key: { CodecId: "string", Payload: "商品/ A " } }]);
        Verify(map.RestoreSelectionParts(parts).Read(new(new() { ["商品/ A "] = "stock" }))
            .Values.Single() is { IsMapKey: true, Value: "商品/ A " });
        Reject<NotSupportedException>(() => map.Select(keys.Key("\uD800")).ExportSelection());

        var text = map.Select(keys.Key("7\0"));
        var stock = new Names(new() { ["7"] = "A", ["7\0"] = "B" });
        Verify(map.RestoreSelectionParts(text.ExportSelection()).Read(stock).Values.Single().Value is "7\0");
        Verify(map.RestoreSelection(text.SaveSelection()).Read(stock).Values.Single().Value is "7\0");

        var table = StructureSchema.From<int[,]>("locations");
        var cells = table.GetRepeat<int>("Cells");
        var coord = table.Select(cells.ByCoordinate(-2, 5).Get(cells.Element.GetField<int>()));
        var indices = coord.ExportSelection();
        Verify(indices.Fields.Single().Elements is [
            { Kind: StructureSelectionKind.ByKey, Key: { CodecId: "array-coordinate", Payload: "-2,5" } }]);
        Verify(table.RestoreSelectionParts(indices).SaveSelection() == coord.SaveSelection());
        RejectPayloads(table, coord, "-2,5\0", "-2\0,5", "-02,5", "-2,+5", "-2,5,0");
    }

    private static T Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Verify(bool ok, [CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidOperationException(expression);
    }
}
