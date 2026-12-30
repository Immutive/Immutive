namespace Immutive.StructuralView.Editing;

// One publication, never a log. An absent owner means there is no reusable proof.
#pragma warning disable CS1591
public readonly struct ImpactPoint
{
    public object? Owner { get; }
    private readonly long revision;
    private readonly string? changed;
    public string? Text { get; }

    internal ImpactPoint(Draft draft)
    {
        if (draft.Batching || draft.Saving || draft.Expired || draft.Root?.HasErrors == true)
            return;
        Owner = draft;
        revision = draft.Revision;
        changed = draft.LastChange;
        Text = draft.LastText;
    }

    public string? ChangeSince(ImpactPoint before)
    {
        if (Owner is not Draft d || !ReferenceEquals(d, before.Owner) ||
            d.Revision != revision || d.Expired || d.Batching || d.Saving)
            return null;
        if (revision == before.revision) return "";
        return revision > before.revision && revision - 1 == before.revision ? changed : null;
    }
}
