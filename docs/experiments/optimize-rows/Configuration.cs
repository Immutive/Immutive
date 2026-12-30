using ConfigurationEditor;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        foreach (int count in new[] { 2, Settings.MaxRows })
        {
            // Nonconsecutive, descending IDs make it observable if an index is used as a key.
            var input = new Draft(new(1, count * 3 / 2),
                [.. Enumerable.Range(0, count).Select(i => new QueueRule(997 - 7 * i, $"Queue {i}", 1 + i % 2))]);
            var saved = Settings.Accept(input) ?? throw new InvalidOperationException("Invalid fixture");
            var session = Draft.StructureSchema.BeginEdit(saved.Edit());
            int iterations = count == 2 ? 2048 : 256;
            var last = input.Queues[^1];

            Measure.Case($"configuration-one-{count}", iterations * 8, () =>
            {
                var row = session.Fields.Queues.ByKey(last.Id);
                int slots = row.Slots.Value;
                if (row.Name.Value != last.Name || slots != last.Slots)
                    throw new InvalidOperationException("Wrong final row");
                return slots;
            });

            int Read(DraftEditSession source)
            {
                var rows = source.Fields.Queues;
                int i = 0, sum = 0;
                foreach (int key in rows.Keys())
                {
                    var expected = input.Queues[i++];
                    var row = rows.ByKey(key);
                    int slots = row.Slots.Value;
                    if (key != expected.Id || row.Name.Value != expected.Name || slots != expected.Slots)
                        throw new InvalidOperationException("Wrong queue order or row");
                    sum += slots;
                }
                if (i != count || sum != input.Pool.Capacity)
                    throw new InvalidOperationException("Incomplete queue scan");
                return sum;
            }

            // The open editor obtains a new table handle each time. Opening from a saved
            // setting also creates a new draft with a new ImmutableArray backing store.
            Measure.Case($"configuration-read-{count}", iterations, () => Read(session));
            Measure.Case($"configuration-open-{count}", iterations,
                () => Read(Draft.StructureSchema.BeginEdit(saved.Edit())));

            var edit = Draft.StructureSchema.BeginEdit(saved.Edit());
            edit.EnableHistory(40);
            edit.ValidateWith(f => DraftRules.Validate(f, false));
            var targets = new string[count + 1];
            targets[0] = edit.Fields.Pool.Capacity.Problem("").Target;
            for (int i = 0; i < count; i++)
                targets[i + 1] = edit.Fields.Queues.ByKey(input.Queues[i].Id).Slots.Problem("").Target;
            if (targets.Distinct().Count() != targets.Length)
                throw new InvalidOperationException("Nonunique edit targets");
            Measure.Case($"configuration-repair-{count}", iterations / 2, () =>
            {
                // Capacity alone falls short. Each queue still fits individually.
                var capacity = edit.Fields.Pool.Capacity;
                capacity.Set(input.Pool.Capacity - 1);
                var issues = edit.Problems;
                if (issues.Count != targets.Length) throw new InvalidOperationException("Missing diagnostic");
                for (int i = 0; i < issues.Count; i++)
                    if (issues[i].Code != "Total" || issues[i].Target != targets[i])
                        throw new InvalidOperationException("Wrong diagnostic target");
                capacity.Set(input.Pool.Capacity);
                if (edit.Problems.Count != 0 || edit.HasPendingChanges)
                    throw new InvalidOperationException("Repair did not clear the draft");
                return issues.Count;
            });
        }
    }
}
