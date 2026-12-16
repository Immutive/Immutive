using Entry = Immutive.StructuralView.Engine.RenderPathIndex.Entry;

namespace Immutive.StructuralView.Engine;

internal static partial class TableRenderer
{
    // Values and status are already escaped by the writer. Names remain raw until output.
    private readonly record struct ValuePair(string? Before, string Value, string? Status, bool Changed = false);

    private sealed class ItemTable(Output output, ReportWriter writer, ProjectionRules? rules)
    {
        private readonly WideTable? wide = output.Layout.TableShape == StructureTableShape.Wide
            ? new(output, writer, rules ?? ProjectionRules.Empty) : null;
        private Dictionary<ProjectionSource, string>? renamedGroups;
        private Dictionary<ProjectionSource, string>? renamedKeys;
        private object? lastSection;
        private string? lastLabel;

        // 辞書を展開すると、親・キー・値は同じ元ノードを指す。親を一つの行とし、キーと値を別の項目にする。
        internal static bool HasCell(ProjectedNode node, Change? change) => node.Role switch
        {
            ProjectionRole.MapEntry => false,
            ProjectionRole.MapKey => true,
            _ => node.Origin.Node is StructureNode.Scalar or StructureNode.Group { Children.Count: 0 } || change is not null
        };

        // Hiding the last value can leave several nested groups with no cells.
        // Walk only already projected nodes, without executing label or key callbacks.
        internal static bool HasOutput(ProjectedNode node)
        {
            if (HasCell(node, node.DirectChange)) return true;
            foreach (var child in node.ChildArray)
                if (HasOutput(child)) return true;
            return false;
        }

        // Descendants can be present on just one side. Keep the name of their paired
        // parent even when the first child is a removal. Never keep cursor entries.
        internal void Match(RenderPaths left, Entry before, RenderPaths right, Entry after)
        {
            if (before.Row.Role == ProjectionRole.MapEntry ||
                before.Row.Role == ProjectionRole.Node && before.Row.Origin.Node is StructureNode.Group &&
                before.Parent?.Row.Role != ProjectionRole.MapEntry)
            {
                var old = left.Path(before);
                var current = right.Path(after);
                if (old != current)
                    (renamedGroups ??= [])[after.Row.Source] = Pair(old, current);
            }
            if (IsElement(before) && IsElement(after))
            {
                var old = left.Path(before, before.Depth);
                var current = right.Path(after, after.Depth);
                if (old != current)
                    (renamedKeys ??= [])[after.Row.Source] = Pair(old, current);
            }
        }

        // 左右の片方だけが辞書を展開している場合、先に出力するキーも値も
        // 同じ見出しを使う。合成された「値」の列名を要素名として使わない。
        internal void MatchEntry(ProjectedNode entry, RenderedSide? side, bool before)
        {
            if (side?.CounterpartName is null || entry.ChildArray is not [_, { Role: ProjectionRole.Node } value] ||
                side.CounterpartName(value) is not { } other) return;
            var name = side.Lookup(entry).Name;
            if (name == other) return;
            (renamedKeys ??= [])[entry.Source] = before ? Pair(name, other) : Pair(other, name);
        }

        private string Pair(string old, string current) => $"{old} {output.Labels.InlineSeparator} {current}";
        private static bool IsElement(Entry e) =>
            e.Row.Origin.Node.Segment is PathSegment.Index or PathSegment.Key &&
            e.Parent?.Row.Role != ProjectionRole.MapEntry;

        private static Entry? Element(Entry entry)
        {
            for (var e = entry; e is not null; e = e.Parent)
                if (IsElement(e)) return e;
            return null;
        }

        private Entry? Section(Entry entry, Entry? element)
        {
            // Lists own their elements. An inner list is never joined to an outer or sibling list.
            if (output.Layout is StructureLayout.Grouped group && (element is null || group.Depth >= element.Depth))
                return RenderPaths.Group(entry, group.Depth);
            return element?.Parent;
        }

        private string Title(RenderPaths paths, Entry? section) =>
            section is null ? output.Labels.Root :
            renamedGroups?.GetValueOrDefault(section.Row.Source) ?? paths.Path(section);

        private string Field(RenderPaths paths, Entry entry, Entry? element, Entry? section)
        {
            if (ReferenceEquals(entry, element)) return output.Labels.Value;
            int skip = output.Layout is StructureLayout.Flat { UseFullPath: false } ? entry.Depth :
                Math.Max(element?.Depth ?? 0, section?.Depth ?? 0);
            return paths.Path(entry, skip);
        }

        internal void Add(RenderPaths paths, Entry entry, ValuePair cell, RenderPaths? other = null,
            Entry? counterpart = null, bool preferBefore = false)
        {
            var element = Element(entry);
            var section = Section(entry, element);
            // Matched sides have a shared source. A single input only needs the projected node.
            object Identity(Entry? e) => e is null ? this : cell.Before is null ? e.Row : e.Row.Source;
            var scope = Identity(section);
            var label = ReferenceEquals(lastSection, scope) ? lastLabel! : Title(paths, section);
            var name = element is null ? label :
                renamedKeys?.GetValueOrDefault(element.Row.Source) ?? paths.Path(element, element.Depth);
            var field = Field(paths, entry, element, section);
            if (counterpart is not null && other is not null)
            {
                var peer = Element(counterpart);
                var alternate = Field(other, counterpart, peer, Section(counterpart, peer));
                if (field != alternate) field = preferBefore ? Pair(field, alternate) : Pair(alternate, field);
            }

            if (wide is not null)
            {
                var row = element ?? section;
                var origin = row?.Row.Origin.Path ?? StructurePath.Root;
                var relative = entry.Row.Origin.Path.RelativeTo(origin);
                wide.Add(scope, label, element is not null, Identity(row), name, origin, relative, field, cell, entry);
            }
            else
            {
                if (!ReferenceEquals(lastSection, scope))
                {
                    var labels = output.Labels;
                    if (lastSection is not null) writer.End();
                    bool grouped = output.Layout is StructureLayout.Grouped || lastSection is not null;
                    if (grouped) writer.Heading(label);
                    var key = element is null ? labels.Root : grouped ? labels.Key : label;
                    if (cell.Before is null) writer.Header(key, labels.Item, labels.Value);
                    else if (output.Inline) writer.Header(key, labels.Item, labels.Value, labels.Change);
                    else writer.Header(key, labels.Item, labels.Before, labels.After, labels.Change);
                }
                if (cell.Before is null)
                    writer.Row(writer.Escape(name), writer.Escape(field), cell.Value);
                else if (output.Inline)
                    writer.Row(writer.Escape(name), writer.Escape(field),
                        $"{cell.Before} {writer.Escape(output.Labels.InlineSeparator)} {cell.Value}", cell.Status!);
                else writer.Row(writer.Escape(name), writer.Escape(field), cell.Before, cell.Value, cell.Status!);
            }
            lastSection = scope;
            lastLabel = label;
        }

        internal void Write(bool single = false)
        {
            if (single && lastSection is null) writer.Note(output.Labels.NoVisibleRows);
            else wide?.Write(single);
        }
    }
}
