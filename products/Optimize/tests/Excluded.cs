using System.Collections.Immutable;

static class Excluded
{
    public static int Sum(ImmutableList<int> values) => values.Sum(x => x);
}
