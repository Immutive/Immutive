namespace Immutive.StructuralView.Engine;

internal static partial class TableRenderer
{
    // Only a wide table needs all visible headings before its first output.
    // Store the visible cells, never a rows × columns matrix.
    private sealed class WideTable(Output output, ReportWriter writer, ProjectionRules rules)
    {
        private sealed class Column(StructurePath path, string label, int? order, int position)
        {
            internal StructurePath Path { get; } = path;
            internal string Label { get; } = label;
            internal int? Order { get; } = order;
            internal int Position { get; } = position;
        }

        private sealed class Line(string name, StructurePath origin)
        {
            internal string Name { get; } = name;
            internal StructurePath Origin { get; } = origin;
            internal Dictionary<Column, ValuePair> Cells { get; } = [];
        }

        private sealed class Section(string label, bool repeated)
        {
            internal string Label { get; } = label;
            internal bool Repeated { get; } = repeated;
            internal Dictionary<object, Line> Lines { get; } = new(ReferenceEqualityComparer.Instance);
            internal Dictionary<(StructurePath, string, ProjectionRole), Column> Columns { get; } = [];

            internal Column[] OrderedColumns()
            {
                // A complete item already has the correct projected order. With
                // disjoint visible fields use the declared rule and original slot.
                var widest = Lines.Values.MaxBy(line => line.Cells.Count)!;
                if (widest.Cells.Count == Columns.Count) return [.. widest.Cells.Keys];
                if (Columns.Values.All(c => c.Path.Count == 1))
                    return Columns.Values.OrderByDescending(c => c.Order.HasValue)
                        .ThenBy(c => c.Order).ThenBy(c => c.Position).ToArray();

                // Preserve the order of nested groups. A field found only on a
                // partial item precedes its next visible neighbour, if any.
                var ordered = new LinkedList<Column>(widest.Cells.Keys);
                var known = new Dictionary<Column, LinkedListNode<Column>>();
                for (var node = ordered.First; node is not null; node = node.Next) known.Add(node.Value, node);
                foreach (var line in Lines.Values)
                {
                    LinkedListNode<Column>? next = null;
                    foreach (var column in line.Cells.Keys.Reverse())
                    {
                        if (!known.TryGetValue(column, out var node))
                        {
                            node = next is null ? ordered.AddLast(column) : ordered.AddBefore(next, column);
                            known.Add(column, node);
                        }
                        next = node;
                    }
                    if (known.Count == Columns.Count) break;
                }
                return [.. ordered];
            }
        }

        private readonly Dictionary<object, Section> sections = new(ReferenceEqualityComparer.Instance);

        internal void Add(object scope, string label, bool repeated, object row, string name,
            StructurePath origin, StructurePath relative, string heading, ValuePair cell, RenderPathIndex.Entry entry)
        {
            if (!sections.TryGetValue(scope, out var table))
                sections.Add(scope, table = new(label, repeated));
            if (!table.Lines.TryGetValue(row, out var line))
                table.Lines.Add(row, line = new(name, origin));
            // Equal translations can refer to distinct fields. A per-item label
            // is also local: it cannot silently relabel the other items.
            // 辞書のキーと値は元の位置が同じで、翻訳した見出しまで一致することがある。
            var identity = (relative, heading, entry.Row.Role);
            if (!table.Columns.TryGetValue(identity, out var column))
            {
                var order = rules.Resolve(entry.Row.Origin).Order;
                var position = relative.LastSegment is PathSegment.Member member &&
                    entry.Parent?.Row.Origin.Node is StructureNode.Group { Layout: { } layout }
                    ? layout.Find(member.Id) : table.Columns.Count;
                table.Columns.Add(identity, column = new(relative, heading, order, position));
            }
            if (!line.Cells.TryAdd(column, cell))
                throw new InvalidOperationException("Two visible values occupy the same table position.");
        }

        private bool ExplicitlyHidden(StructurePath origin, StructurePath field)
        {
            if (rules.Paths.IsEmpty) return false;
            for (var path = origin.Concat(field); path.Count > origin.Count; path = path.Parent!)
                if (rules.Paths.TryGetValue(path, out var rule) && rule.Ignore == true)
                    return true;
            return false;
        }

        internal void Write(bool single)
        {
            var absent = writer.State(output.Labels.NotProjected);
            var hidden = writer.State(output.Labels.Hidden);
            var separator = writer.Escape(output.Labels.InlineSeparator);
            bool split = !single && !output.Inline;
            foreach (var table in sections.Values)
            {
                bool grouped = output.Layout is StructureLayout.Grouped || sections.Count > 1;
                if (grouped) writer.Heading(table.Label);
                var first = table.Repeated ? (grouped ? output.Labels.Key : table.Label) : output.Labels.Item;
                var columns = table.OrderedColumns();
                if (split)
                {
                    var headings = new string[1 + columns.Length * 3];
                    headings[0] = first;
                    for (int i = 0; i < columns.Length; i++)
                    {
                        headings[i * 3 + 1] = $"{columns[i].Label} ({output.Labels.Before})";
                        headings[i * 3 + 2] = $"{columns[i].Label} ({output.Labels.After})";
                        headings[i * 3 + 3] = $"{columns[i].Label} ({output.Labels.Change})";
                    }
                    writer.Header(headings);
                }
                else writer.Header([first, .. columns.Select(c => c.Label)]);
                var row = new string[columns.Length * (split ? 3 : 1)];
                foreach (var line in table.Lines.Values)
                {
                    for (int i = 0; i < columns.Length; i++)
                    {
                        if (!line.Cells.TryGetValue(columns[i], out var pair))
                        {
                            var state = ExplicitlyHidden(line.Origin, columns[i].Path) ? hidden : absent;
                            if (split)
                            {
                                row[i * 3] = row[i * 3 + 1] = state;
                                row[i * 3 + 2] = "";
                            }
                            else row[i] = state;
                            continue;
                        }
                        if (split)
                        {
                            row[i * 3] = pair.Before!;
                            row[i * 3 + 1] = pair.Value;
                            row[i * 3 + 2] = pair.Status!;
                            continue;
                        }
                        row[i] = pair.Before is { } old ? $"{old} {separator} {pair.Value}" : pair.Value;
                        if (pair.Changed) row[i] += $" ({pair.Status})";
                    }
                    writer.Row(writer.Escape(line.Name), row);
                }
                writer.End();
            }
        }
    }
}
