using System.Collections.Immutable;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using ConfigurationEditor;
using Q = P4a.Edit<ConfigurationEditor.QueueRule>;

namespace P4a;

// A separate workload. Never relax the limit of 32 queues on Settings.
[GenerateStructureSchema("sheet"), GenerateStructureEdits]
public sealed record Sheet(ImmutableArray<QueueRule> Rows);

internal static class Wide
{
    internal const int Count = 4096;
    internal static readonly Sheet Original = new([.. Enumerable.Range(1,Count).Select(i => new QueueRule(i*2,"A",1))]);
    internal static readonly Q[] Changes = [Q.Set(Count*2, 2)];

    internal static Sheet Stage(Mode mode, Sheet input, Q[] changes)
    {
        if (mode is Mode.A or Mode.B) return new(Rows<QueueRule,QueueShape>.Apply(input.Rows, changes));
        if (mode == Mode.C)
        {
            var rows = input.Rows.ToBuilder();
            foreach (var change in changes)
            {
                int index = 0;
                while (index < rows.Count && rows[index].Id != change.Key) index++;
                if (index == rows.Count || change.Kind != Kind.Set) throw new ArgumentException();
                rows[index] = rows[index] with { Slots = change.Value };
            }
            return new(rows.DrainToImmutable());
        }
        return Edit(input, changes);
    }

    private static Sheet Edit(Sheet input, Q[] changes)
    {
        var edit = Sheet.StructureSchema.BeginEdit(input, validation:false);
        edit.Batch(fields =>
        {
            foreach (var op in changes) fields.Rows.ByKey(op.Key).Slots.Set(op.Value);
        });
        return edit.TryBuild(out var value, out var error) ? value : throw error!;
    }

#if COUNT_CALLS
    internal static int Checks;
#endif
    internal static Sheet? Accept(Sheet draft)
    {
#if COUNT_CALLS
        Checks++;
#endif
        long total = 0;
        var keys = new HashSet<int>(draft.Rows.Length);
        foreach (var row in draft.Rows)
        {
            if (row.Slots < 1 || !keys.Add(row.Id)) return null;
            total += row.Slots;
        }
        return total <= Count+1 ? draft : null;
    }

    internal static void Verify(Mode mode)
    {
        var result = Accept(Stage(mode, Original, Changes))!;
        Contracts.Require(result.Rows[^1].Slots == 2 && Original.Rows[^1].Slots == 1 &&
            Original.Rows.Zip(result.Rows).Count(pair => ReferenceEquals(pair.First,pair.Second)) == Count-1, "Wide sharing");
        Contracts.Require(Accept(Stage(mode, Original, [Q.Set(2,2), .. Changes])) == null, "Wide sum");
    }
}
