using ConfigurationEditor;
using Immutive.StructuralView;

namespace Trial;

internal static class Workload
{
    internal static void Run()
    {
        var valid = new Draft(new(1, 64), [new(41, "A", 61), new(7, "B", 3)]);
        var single = valid with { Pool = new(1, 63) };
        var multiple = new Draft(new(1, 65), [new(41, "A", 62), new(7, "B", 3)]);
        var limit = StructurePath.Root.AppendMember("Pool").AppendMember("Capacity");
        var queues = StructurePath.Root.AppendMember("Queues");
        var a = queues.AppendKey(41).AppendMember("Slots");
        var b = queues.AppendKey(7).AppendMember("Slots");

        int Check(Draft draft, int expected)
        {
            var (settings, issues) = Settings.Evaluate(draft);
            bool matched = expected switch
            {
                0 => settings?.Pool.Allocated == 64 && issues.Count == 0,
                1 => settings == null && issues is [{ Code: "Total", Value: 64, Rule.Members: ["Allocated", "Capacity"] }] &&
                     issues[0].Paths.Count == 3 && issues[0].Paths[0].Equals(limit) &&
                     issues[0].Paths[1].Equals(a) && issues[0].Paths[2].Equals(b),
                // Two RangeAttribute failures have separate member lists and targets.
                2 => settings == null && issues is [{ Code: "RangeAttribute", Value: 65, Rule.Members: ["Capacity"] },
                                                     { Code: "RangeAttribute", Value: 65, Rule.Members: ["Allocated"] }] &&
                     issues[0].Paths.Count == 1 && issues[0].Paths[0].Equals(limit) &&
                     issues[1].Paths.Count == 2 && issues[1].Paths[0].Equals(a) && issues[1].Paths[1].Equals(b),
                _ => false
            };
            if (!matched) throw new InvalidOperationException("Wrong capacity or allocation rule");
            return issues.Count;
        }

        Measure.Case("configuration-valid", 4096, () => Check(valid, 0));
        Measure.Case("configuration-single", 4096, () => Check(single, 1));
        Measure.Case("configuration-multiple", 4096, () => Check(multiple, 2));

        var edit = Draft.StructureSchema.BeginEdit(valid);
        edit.ValidateWith(fields => DraftRules.Validate(fields, false));
        var capacity = edit.Fields.Pool.Capacity;
        var slots = edit.Fields.Queues.ByKey(41).Slots;
        string[] targets = [capacity.Problem("").Target, slots.Problem("").Target,
                            edit.Fields.Queues.ByKey(7).Slots.Problem("").Target];
        Measure.Case("configuration-repair", 256, () =>
        {
            capacity.Set(65);
            slots.Set(62);
            var issues = edit.Problems;
            if (issues.Count != 3) throw new InvalidOperationException("Expected three field targets");
            for (int i = 0; i < issues.Count; i++)
                if (issues[i].Code != "RangeAttribute" || issues[i].Target != targets[i])
                    throw new InvalidOperationException("Wrong editor target");
            slots.Set(61);
            capacity.Set(64);
            if (edit.Problems.Count != 0 || edit.HasPendingChanges)
                throw new InvalidOperationException("Correction failed");
            return issues.Count;
        });
    }
}
