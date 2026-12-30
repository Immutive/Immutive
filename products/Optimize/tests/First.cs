using System.Collections.Immutable;

// Identical source files make an interception location ambiguous.
file static class LocalRule
{
    internal static int Evaluate(ImmutableList<int> rows) => rows.Sum(x => x);
}
