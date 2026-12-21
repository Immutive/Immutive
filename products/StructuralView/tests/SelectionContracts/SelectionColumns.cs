using Immutive.StructuralView;
using Columns = Scenarios.Case24.Columns;
using Step = Scenarios.Case24.Step;

internal static partial class SelectionParts
{
    private static StructureSelectionParts CheckColumns(StructureSchema<Dispatch> schema, StructureSelectionParts parts)
    {
        // Exercise the actual Playground adapter with a different model and reversed storage order.
        // Playground の列変換を、異なるモデルと逆順の保存データで検査する。
        var stored = Columns.Split(parts);
        Verify(stored.Items is [{ Number: 1 }, { Number: 0 }]);
        Verify(stored.Steps is [{ Number: 1, Depth: 1 }, { Number: 1, Depth: 0 },
            { Number: 0, Depth: 1 }, { Number: 0, Depth: 0 }]);
        var all = stored.Steps[0];
        var key8 = stored.Steps[1];
        var second = stored.Steps[2];
        var key7 = stored.Steps[3];

        Reject<InvalidDataException>(() => (stored with { Count = 3 }).Join());
        Reject<InvalidDataException>(() => (stored with { Items = [stored.Items[0], stored.Items[0]] }).Join());
        Reject<InvalidDataException>(() => (stored with { Items = [stored.Items[0] with { Number = 2 }, stored.Items[1]] }).Join());
        Reject<InvalidDataException>(() => (stored with { Items = [stored.Items[1]], Steps = [key7, second] }).Join());
        InvalidDataException RejectSteps(params Step[] steps) =>
            Reject<InvalidDataException>(() => (stored with { Steps = steps }).Join());
        RejectSteps(all, key8, second, key7, key7 with { Number = 2 });
        RejectSteps(all, key8, second, key7 with { Number = -1 });
        RejectSteps(all, key8, second, key7 with { Depth = 1 });
        RejectSteps(all, key8, second with { Depth = 2 }, key7);
        RejectSteps(all, key8, second);

        // Six incomplete combinations. None may turn into a missing key for All.
        // キーの一部だけがある六通りを確認する。All でも黙ってキーなしに変換しない。
        for (int mask = 1; mask < 7; mask++)
        {
            Step Partial(Step s) => s with
            {
                Codec = (mask & 1) != 0 ? key7.Codec : null,
                Version = (mask & 2) != 0 ? key7.Version : null,
                Payload = (mask & 4) != 0 ? key7.Payload : null
            };
            Verify(RejectSteps(Partial(all), key8, second, Partial(key7)).Message.Contains("0, 1"));
        }

        // Once the columns are intact, let the schema report the original request indices.
        // 列がそろったらスキーマで復元し、正しい指定の前後で元の選択番号が残ることを確かめる。
        void InvalidRequest(params Step[] steps) =>
            Verify(Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(
                (stored with { Steps = steps }).Join())).Errors is [{ SelectionIndex: 0 }]);
        InvalidRequest(all, key8, key7);
        InvalidRequest(all, key8, second, key7 with { Codec = null, Version = null, Payload = null });
        InvalidRequest(all, key8, second, key7 with { Payload = "" });
        var three = Columns.Split(new(parts.Version, parts.SchemaId, [parts.Fields[0], parts.Fields[1], parts.Fields[0]]));
        var bad = three with { Steps = three.Steps.Select(s => (s.Number, s.Depth) switch
        {
            (0, 0) => s with { Version = 99 },
            (2, 0) => s with { Codec = "string" },
            _ => s
        }).ToArray() };
        var errors = Reject<StructureSelectionRestoreException>(() => schema.RestoreSelectionParts(bad.Join())).Errors;
        Verify(errors is [{ SelectionIndex: 0 }, { SelectionIndex: 2 }]);
        Verify(errors.All(e => (e.SchemaId, e.FieldId) == (parts.Fields[0].SchemaId, parts.Fields[0].FieldId)));
        return stored.Join();
    }
}
