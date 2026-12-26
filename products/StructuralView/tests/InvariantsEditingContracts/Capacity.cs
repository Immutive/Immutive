using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

// No resource file. A missing translation must not change the result between
// a standalone factory, a draft and the error attached to its editor.
internal sealed class NoMessages;

[StructureDisplayResource(typeof(NoMessages))]
[GenerateInvariantFactory, GenerateStructureSchema("capacity"), GenerateStructureEdits]
public sealed partial class Capacity
{
    public string Name { get; }
    [Range(1, 64)] public int Limit { get; }
    [Range(1, 64)] public int Allocated { get; }

    [Invariant(nameof(Allocated), nameof(Limit), Code = "Total")]
    private static bool Fits(int allocated, int limit) => allocated <= limit;

    internal static async Task Check()
    {
        var original = Create("A", 8, 8);
        var edit = Capacity.StructureSchema.BeginEdit(original);
        edit.Fields.Name.Set(null!);
        edit.Fields.Limit.Set(0);
        if (TryCreate(null!, 0, 8, out var invalid, out var failures) || invalid != null ||
            failures is not [{ Code: "RequiredAttribute", Members: ["Name"] },
                { Code: "RangeAttribute", Members: ["Limit"] },
                { Code: "Total", Members: ["Allocated", "Limit"] }] ||
            edit.Validation?.Issues.Count != 3 || edit.Problems.Count != 4)
            throw new Exception("A null name and an invalid capacity must report all three violations.");
        foreach (var failure in failures)
        {
            var issue = edit.Validation.Issues.Single(i => i.Code == failure.Code);
            if (issue.Warning || !issue.Targets.SequenceEqual(failure.Members.Select(m => "$/" + m)))
                throw new Exception("Incorrect validation target: " + failure.Code);
            foreach (string locale in new[] { "en-US", "ja-JP" })
            {
                var culture = CultureInfo.GetCultureInfo(locale);
                var problems = edit.Problems.Where(p => p.Code == failure.Code);
                if (failure.GetMessage(culture) != failure.Code || issue.GetMessage(culture) != failure.Code ||
                    problems.Count(p => p.GetMessage(culture) == failure.Code) != failure.Members.Count)
                    throw new Exception($"Missing translation for {locale}: {failure.Code} vs {issue.GetMessage(culture)}");
            }
        }
        edit.Fields.Name.Revert();
        edit.Fields.Limit.Set(7);
        if (edit.Validation?.Issues is not [{ Code: "Total" }] ||
            await edit.CommitConfirmedAsync((_, _) => throw new Exception("Saved an overallocated configuration")) ||
            !ReferenceEquals(original, edit.Original))
            throw new Exception("A rejected parent limit must leave the original intact.");
        edit.Fields.Allocated.Set(7);
        if (!edit.Validation!.IsValid || edit.Problems.Count != 0 ||
            !await edit.CommitAsync((value, _) => Task.FromResult<Capacity?>(value)) ||
            edit.Original is not { Name: "A", Limit: 7, Allocated: 7 } || original.Limit != 8)
            throw new Exception("Repairing the allocation should clear all problems and commit both changes.");
    }
}

[StructureDisplayResource(typeof(NoMessages))]
public sealed record OrdinaryLimit([property: Range(1, 64, ErrorMessage = "Choose between 1 and 64.")] int Limit);
