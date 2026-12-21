namespace Immutive.StructuralView.Blazor;

// These preferences are local to one editor and one table address. Keep only
// placement IDs here: retaining an Item would retain a stale draft binding.
internal sealed class GridColumns
{
    private readonly Dictionary<string, int> widths = new();
    private readonly HashSet<string> hidden = [];
    private readonly Dictionary<string, int> positions = new();
    internal string? Pinned { get; private set; }

    internal static bool CanMove(Item column) => column.Input != null;

    internal bool Hidden(Item column) => CanMove(column) && hidden.Contains(column.Member.Id);

    internal void Show(string id, bool visible)
    {
        if (visible) hidden.Remove(id);
        else hidden.Add(id);
        if (!visible && Pinned == id) Pinned = null;
    }

    internal void Pin(string id) => Pinned = Pinned == id ? null : id;

    internal int Width(string id) => widths.GetValueOrDefault(id, 160);
    internal void Resize(string id, int pixels) => widths[id] = Math.Clamp(pixels, 96, 1024);
    internal string? Style(string id) => widths.TryGetValue(id, out var size) ?
        $"width:{size}px;min-width:{size}px;max-width:{size}px" : null;

    // Reorder only sibling input slots. Keys, computed values, summaries and
    // child tables stay in their original slots even when an input is hidden.
    internal Item[] Apply(Item[] source)
    {
        if (positions.Count != 0)
        {
            var result = source.ToArray();
            foreach (var siblings in source.Select((item, index) => (item, index))
                         .Where(x => CanMove(x.item)).GroupBy(x => x.item.Bands.LastOrDefault()))
            {
                var slots = siblings.Select(x => x.index).ToArray();
                var ordered = siblings.OrderBy(x => positions.GetValueOrDefault(x.item.Member.Id, x.index));
                int next = 0;
                foreach (var column in ordered) result[slots[next++]] = column.item;
            }
            source = result;
        }
        var shown = source.Where(c => !Hidden(c)).ToArray();
        return shown.Length == 0 ? source : shown;
    }

    internal static Item[] Siblings(Item[] columns, Item column) => columns
        .Where(c => CanMove(c) && c.Bands.SequenceEqual(column.Bands)).ToArray();

    internal void Move(Item[] columns, string id, string destination)
    {
        int from = Array.FindIndex(columns, c => c.Member.Id == id);
        int to = Array.FindIndex(columns, c => c.Member.Id == destination);
        if (from < 0 || to < 0 || from == to || !CanMove(columns[from]) || !CanMove(columns[to]) ||
            !columns[from].Bands.SequenceEqual(columns[to].Bands)) return;
        var peers = Siblings(columns, columns[from]).ToList();
        var selected = columns[from];
        int index = peers.IndexOf(columns[to]);
        peers.Remove(selected);
        peers.Insert(index, selected);
        int i = 0;
        for (int slot = 0; slot < columns.Length; slot++)
            if (CanMove(columns[slot]) && columns[slot].Bands.SequenceEqual(selected.Bands))
                positions[peers[i++].Member.Id] = slot;
    }
}

internal readonly record struct Band(string Id, string Label);
internal readonly record struct Header(Item Column, string Label, int Span, int Rows)
{
    // Generate spans over contiguous runs. Two translated labels can be
    // identical without referring to the same member or the same parent.
    internal static IEnumerable<Header> Level(Item[] columns, int depth, int levels)
    {
        for (int i = 0; i < columns.Length;)
        {
            var item = columns[i];
            if (depth >= item.Bands.Length)
            {
                if (depth == item.Bands.Length) yield return new(item, item.Label, 1, levels - depth);
                i++;
                continue;
            }
            int end = i + 1;
            while (end < columns.Length && columns[end].Bands.Length > depth &&
                columns[end].Bands.AsSpan(0, depth + 1).SequenceEqual(item.Bands.AsSpan(0, depth + 1)))
                end++;
            yield return new(item, item.Bands[depth].Label, end - i, 0);
            i = end;
        }
    }
}
