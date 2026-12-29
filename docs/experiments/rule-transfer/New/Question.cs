using System.Collections.Immutable;

// The delegates below are for differential testing against ordinary C#.
internal sealed record Question(Query<Invoice> Query, Func<ImmutableArray<Invoice>,int> Full)
{
    public int Count(ImmutableArray<Invoice> rows, int start, int length)
    {
        int count = 0;
        foreach (var row in rows.AsSpan(start, length)) count += Query.Rule.Hit(Query.Code(row));
        return count;
    }
    public int Answer(int count) => Query.Threshold is int k ? count >= k ? 1 : 0 : count;
    public string Display(int value) => Query.Threshold == null ? $"{value}件" : value == 1 ? "はい" : "いいえ";

    public static Question[] All() => [
        new(ReviewDerived.Cases, Review.Cases), new(ReviewDerived.Rewritten, Review.Rewritten),
        new(ReviewDerived.NoFlag, Review.NoFlag), new(ReviewDerived.Revised, Review.Revised),
        new(ReviewDerived.Two, rows => Review.Two(rows) ? 1 : 0),
        new(ReviewDerived.WithCap, Review.WithCap), new(ReviewDerived.Broader, Review.Broader),
        new(ReviewDerived.AtLeastOne, rows => Review.AtLeastOne(rows) ? 1 : 0)
    ];
}
