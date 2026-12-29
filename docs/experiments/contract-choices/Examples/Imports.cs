using System.Linq.Expressions;

internal static class Imports
{
    // A delivery and its retries carry the same event ID and quantity 7.
    private readonly record struct Batch(int Total, bool Seen, bool Closed);
    private enum Request { Import, Close, Read }

    public static IEnumerable<object> Models()
    {
        static object Define(string name, Expression<Func<Batch, Request, Batch, int, NoCommand, bool>> rule)
            => Contract.Define<Batch, Request, int, NoCommand>(name, new(0, false, false),
                [new(0, false, false), new(7, false, false), new(7, true, false), new(14, true, false),
                 new(0, false, true), new(7, false, true), new(7, true, true), new(14, true, true)],
                Enum.GetValues<Request>(), [-1, 0, 7, 14], [NoCommand.None],
                (s, q) => s.Closed == (q == Request.Read), rule);

        Expression<Func<Batch, Request, Batch, int, NoCommand, bool>> weak =
            (s, q, next, reply, _) =>
                reply == (q == Request.Read ? s.Total : -1) &&
                (q == Request.Import
                    ? !next.Closed && next.Total == (s.Seen ? s.Total : s.Total + 7) &&
                        (s.Total == 0 || next.Seen)
                    : next.Closed && next.Seen == s.Seen && next.Total == s.Total);

        yield return Define("imports.weak", weak);
        yield return Define("imports.strict", weak.And((s, q, next, reply, _) =>
            q != Request.Import || next.Seen));
    }
}
