using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.Invariants.Generator;

// One model. Each edge requires To >= From + Gap. A strict integer comparison
// costs one step. A literal is a node whose lower and upper bounds are equal.
internal sealed class ComparisonSet
{
    private static readonly DiagnosticDescriptor Conflict = new("INV005", "Conflicting integer comparisons",
        "No integers in the declared ranges can satisfy these rules together: {0}. Check the bounds and operators.",
        "Invariants", DiagnosticSeverity.Info, true);

    private sealed class Node(int minimum, int maximum)
    {
        internal long Lower = minimum;
        internal readonly int Upper = maximum;
        internal Edge? Previous;
    }

    private sealed class Rule(string text, Location location)
    {
        internal readonly string Text = text;
        internal readonly Location Location = location;
    }

    private sealed class Edge(Node from, Node to, int gap, Rule rule)
    {
        internal readonly Node From = from;
        internal readonly Node To = to;
        internal readonly int Gap = gap;
        internal readonly Rule Rule = rule;
    }

    // Bound work in the compiler. A conflict in a subset still rules out the whole model.
    private const int Limit = 128;
    private readonly Dictionary<string, Node> nodes = new();
    private readonly List<Edge> edges = new();
    private int count;

    internal void Add((int Min, int Max, string Text) left, (int Min, int Max, string Text) right,
        BinaryOperatorKind kind, string method, BinaryExpressionSyntax expression)
    {
        if (count >= Limit) return;
        if (kind is not (BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or
            BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual or BinaryOperatorKind.Equals))
            return;
        count++;

        // Within one model the text is either a numeric literal or a unique property
        // name and its fixed bounds. Parameter names and diagnostic codes can repeat.
        Node Get((int Min, int Max, string Text) bound)
        {
            if (!nodes.TryGetValue(bound.Text, out var node))
                nodes.Add(bound.Text, node = new Node(bound.Min, bound.Max));
            return node;
        }

        var x = Get(left);
        var y = Get(right);
        var rule = new Rule($"{method} ({left.Text} {expression.OperatorToken.Text} {right.Text})",
            expression.GetLocation());
        int gap = kind is BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThan ? 1 : 0;
        if (kind is BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual)
            edges.Add(new Edge(y, x, gap, rule));
        else
            edges.Add(new Edge(x, y, gap, rule));
        if (kind == BinaryOperatorKind.Equals) edges.Add(new Edge(y, x, 0, rule));
    }

    internal void ReportConflict(SourceProductionContext output)
    {
        if (count < 2) return;
        // Longest lower-bound paths. Without a positive cycle every strongest
        // bound has a simple path of at most nodes.Count - 1 edges.
        for (int pass = 0; pass < nodes.Count; pass++)
        {
            output.CancellationToken.ThrowIfCancellationRequested();
            bool changed = false;
            foreach (var edge in edges)
            {
                long lower = edge.From.Lower + edge.Gap;
                if (lower <= edge.To.Lower) continue;
                changed = true;
                edge.To.Lower = lower;
                edge.To.Previous = edge;
                if (lower > edge.To.Upper || pass == nodes.Count - 1)
                {
                    Report(output, edge.To);
                    return;
                }
            }
            if (!changed) return;
        }
    }

    private static void Report(SourceProductionContext output, Node end)
    {
        // Follow the evidence back to its starting bound or to a strict cycle.
        // Exclude the path out of a cycle: it is not needed for the contradiction.
        var path = new List<Rule>();
        var seen = new Dictionary<Node, int>();
        for (var node = end; node.Previous is { } edge; node = edge.From)
        {
            if (seen.TryGetValue(node, out int start))
            {
                path.RemoveRange(0, start);
                break;
            }
            seen.Add(node, path.Count);
            path.Add(edge.Rule);
        }
        var rules = path.Distinct().OrderBy(r => r.Location.SourceSpan.Start).ToArray();
        output.ReportDiagnostic(Diagnostic.Create(Conflict, rules[0].Location,
            additionalLocations: rules.Skip(1).Select(r => r.Location), properties: null,
            messageArgs: new object[] { string.Join(", ", rules.Select(r => r.Text)) }));
    }
}
