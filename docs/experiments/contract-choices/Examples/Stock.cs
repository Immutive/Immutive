using System.Linq.Expressions;

internal static class Stock
{
    // The lines replace this order’s hold. Other orders already use 10 of 40 units.
    private readonly record struct Request(bool Lookup, int First, int Second);
    private enum Reply { Changed, Denied, Empty, Eight, Thirty }

    public static IEnumerable<object> Models()
    {
        static object Define(string name, Expression<Func<int, Request, int, Reply, NoCommand, bool>> rule)
            => Contract.Define<int, Request, Reply, NoCommand>(name, 8, [8, 0, 30],
                [new(false, 13, 18), new(false, 13, 17), new(true, 0, 0)],
                Enum.GetValues<Reply>(), [NoCommand.None], (held, q) => true, rule);

        Expression<Func<int, Request, int, Reply, NoCommand, bool>> weak =
            (held, q, next, reply, _) => q.Lookup
                ? next == held && reply == (held == 8 ? Reply.Eight : held == 0 ? Reply.Empty : Reply.Thirty)
                : q.First + q.Second + 10 <= 40
                    ? reply == Reply.Changed && next == q.First + q.Second
                    : reply == Reply.Denied && (next == held || next == 0);

        yield return Define("stock.weak", weak);
        yield return Define("stock.strict", weak.And((held, q, next, reply, _) =>
            reply != Reply.Denied || next == held));
    }
}
