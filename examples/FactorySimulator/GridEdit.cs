using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace FactorySimulator;

internal sealed partial class Editor
{
    // A rectangle over the selected IDs in display order. Gaps between rows
    // stay outside the range. Bind only to this particular edit session.
    private EditRange? Range(DraftEditSession draft, IReadOnlyList<int> ids, bool machines,
        Dictionary<Cell, string>? input = null)
    {
        if (ids is null || ids.Count == 0) return null;
        var available = machines ? Working.Machines.Select(r => r.Id).ToHashSet()
            : Working.Rates.Select(r => r.Id).ToHashSet();
        if (ids.Count > available.Count) return null;
        var keys = ids.ToArray();
        if (keys.Any(id => !available.Remove(id))) return null;

        static EditAccess Allow() => new(EditMode.Editable);
        EditCell Bind(Cell c)
        {
            string Remember(string text)
            {
                if (input != null && Read(c) != text) input[c] = text;
                return text;
            }
            (bool, decimal) ParseNumber(string text)
            {
                // Copy protects a leading +. Numeric cells use our strict parser
                // even after removing that one clipboard escape.
                if (text.StartsWith("'+", StringComparison.Ordinal)) text = text[1..];
                return (TryNumber(Remember(text), out decimal number), number);
            }
            return Field(draft, c) switch
            {
                EditField<string> code => code.Bind(Allow, _ => Read(c), text => (true, Remember(text))),
                EditField<decimal> number => number.Bind(Allow, _ => Read(c), ParseNumber),
                _ => throw new InvalidOperationException("Unknown grid column")
            };
        }
        string table = machines ? "Machines" : "Rates";
        return new EditRange(keys.Select(id => new[] {
            Bind(new(table, id, machines ? "Uptime" : "Product")),
            Bind(new(table, id, machines ? "Power" : "Speed")) }));
    }

    public string Copy(IReadOnlyList<int> ids, bool machines)
    {
        // EditRange protects formula-like text and quotes values. Keep the
        // textarea to one physical line per row and exactly one separator.
        var text = Range(session, ids, machines)?.Copy()?.Replace("\r\n", "\n");
        if (text == null || text.Count(ch => ch == '\n') != ids.Count - 1 ||
            text.Contains('\r') || text.Count(ch => ch == '\t') != ids.Count) return "";
        return text;
    }

    public bool Paste(IReadOnlyList<int> ids, bool machines, string text, long expectedRevision)
    {
        if (expectedRevision != Revision || Held || text is null) return false;
        // Do not publish the staged values or spelling until the complete factory
        // passes validation. One application checkpoint covers all selected rows.
        var proposed = Draft.StructureSchema.BeginEdit(Working);
        var input = new Dictionary<Cell, string>();
        if (Range(proposed, ids, machines, input) is not { } range ||
            proposed.Paste(range, text) != PasteResult.Applied) return false;
        if (input.Count == 0) return true;
        if (!proposed.TryBuild(out var candidate, out _) || Factory.Validate(candidate).Count != 0) return false;
        Update(state with { Working = candidate, Text = state.Text.SetItems(input) });
        return true;
    }
}
