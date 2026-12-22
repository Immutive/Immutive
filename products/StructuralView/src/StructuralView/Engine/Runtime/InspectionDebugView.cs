using System.Globalization;
using System.Text;

namespace Immutive.StructuralView.Engine;

// Debugger-only previews deliberately avoid arbitrary ToString, equality,
// user formatters, domain getters, traversal of child nodes and lazy evaluation.
internal static class InspectionDebugView
{
    private const int MaxText = 48;
    private const int MaxSegments = 6;

    private static string Clip(string value)
    {
        var length = Math.Min(value.Length, MaxText);
        var text = new StringBuilder(length + 1);
        for (var i = 0; i < length; i++)
        {
            var c = value[i];
            text.Append(c switch
            {
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                '\\' => "\\\\",
                '"' => "\\\"",
                _ when char.IsControl(c) || c is '\u2028' or '\u2029' => "?",
                _ => c.ToString()
            });
        }
        if (length < value.Length) text.Append('…');
        return text.ToString();
    }

    internal static string Value(object? value) => value switch
    {
        null => "null",
        string s => "\"" + Clip(s) + "\"",
        char c => "\"" + Clip(c.ToString()) + "\"",
        bool b => b ? "true" : "false",
        byte or sbyte or short or ushort or int or uint or long or ulong or
        float or double or decimal or DateTime or DateTimeOffset or TimeSpan or Guid
            => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture),
        _ => "<" + Clip(value.GetType().Name) + ">"
    };

    internal static string Segment(PathSegment segment) => segment switch
    {
        PathSegment.Root => "$",
        PathSegment.Member member => "." + Clip(member.Id),
        PathSegment.Index index => "[" + index.Position.ToString(CultureInfo.InvariantCulture) + "]",
        PathSegment.Key key => "[" + Value(key.Value) + "]",
        _ => "<?>"
    };

    internal static string Path(StructurePath path)
    {
        var segments = new Stack<string>(MaxSegments);
        var current = path;
        while (!current.IsRoot && segments.Count < MaxSegments)
        {
            segments.Push(Segment(current.LastSegment!));
            current = current.Parent!;
        }
        return (current.IsRoot ? "$" : "$…") + string.Concat(segments);
    }

    internal static string OptionalPath(StructurePath? path) => path is null ? "<absent>" : Path(path);

    internal static string Node(StructureNode node) => node switch
    {
        StructureNode.Scalar scalar => Segment(scalar.Segment) + " = " + Value(scalar.Value)
            + " (" + Clip(scalar.DeclaredType.Name) + ")",
        StructureNode.Group group => Segment(group.Segment) + " (" + group.Kind
            + ", Count = " + group.Children.Count + ")",
        _ => "<?>"
    };

    internal static string Change(Change change) => change switch
    {
        Immutive.StructuralView.Engine.Change.Modified { Before: StructureNode.Scalar b, After: StructureNode.Scalar a }
            => "Modified " + Path(change.Path) + ": " + Value(b.Value) + " -> " + Value(a.Value),
        Immutive.StructuralView.Engine.Change.Added => "Added " + Path(change.Path),
        Immutive.StructuralView.Engine.Change.Removed => "Removed " + Path(change.Path),
        Immutive.StructuralView.Engine.Change.Modified => "Modified " + Path(change.Path),
        Immutive.StructuralView.Engine.Change.Reordered reordered
            => "Reordered " + Path(change.Path) + " (Count = " + reordered.BeforeOrder.Count + ")",
        _ => "<?>"
    };

    internal static string Projected(ProjectedNode node)
        => node.Role + " " + Path(node.Origin.Path) + " (Count = " + node.ChildCount + ")";

    internal static string Row(ComparisonRow row)
        => "Before = " + OptionalPath(row.Before?.Origin.Path)
        + ", After = " + OptionalPath(row.After?.Origin.Path);
}
