using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.StructuralView;

[GenerateStructureSchema("limits"), GenerateStructureEdits]
internal sealed record Limits(ImmutableArray<Limit> Rows, ImmutableArray<int> Samples);

[GenerateStructureValidation]
internal sealed partial record Limit([property: StructureSchemaKey] int Id,
    [property: Range(1, 10)] int Value, int Threshold)
{
    [StructureRule(nameof(Value), nameof(Threshold), Warning = true)]
    private static bool WithinLimit(int value, int threshold) => value <= threshold;
}

internal static class EditLimits
{
    internal static async Task Check()
    {
        // Only the generated editor preserves the model metadata. A direct call
        // to WithinLimit would mask the loss of that rule during trimming.
        var source = new Limits([new(7, 3, 4), new(2, 0, 5)], [5, 5]);
        var edit = Limits.StructureSchema.BeginEdit(source);
        edit.EnableHistory(2);
        var row = StructurePath.Root.AppendMember("Rows").AppendKey(2);
        var value = row.AppendMember("Value");
        if (edit.Validation?.Issues is not [{ Code: "RangeAttribute", Paths: [var invalid] }] ||
            !invalid.Equals(value))
            throw new InvalidOperationException("Missing annotation on an untouched row.");

        edit.Fields.Samples.ByIndex(1).Set(6);
        edit.Fields.Rows.ByKey(2).Value.Set(-1);
        if (await edit.CommitConfirmedAsync((_, _) => throw new InvalidOperationException("Saved an error.")))
            throw new InvalidOperationException("Unexpected commit with an error.");

        edit.Fields.Rows.ByKey(2).Value.Set(6);
        if (!edit.Undo() || edit.Validation?.IsValid != false || !edit.Redo() ||
            edit.Validation?.Issues is not [{ Code: "WithinLimit", Warning: true, Paths: var paths }] ||
            !paths.SequenceEqual([value, row.AppendMember("Threshold")]) ||
            await edit.CommitAsync((_, _) => throw new InvalidOperationException("Saved without confirmation.")))
            throw new InvalidOperationException("Lost generated rule or its keyed targets.");

        if (!await edit.CommitConfirmedAsync((candidate, _) => Task.FromResult<Limits?>(candidate)) ||
            edit.HasChanges || source.Rows[1].Value != 0 || edit.Original.Rows[1].Value != 6 ||
            !ReferenceEquals(source.Rows[0], edit.Original.Rows[0]) ||
            source.Samples is not [5, 5] || edit.Original.Samples is not [5, 6])
            throw new InvalidOperationException("Unexpected draft or saved model.");
        Console.WriteLine("Native AOT: positional and keyed edits + validation + history + confirmed commit PASS");
    }
}
