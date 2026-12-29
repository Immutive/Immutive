using System.Linq.Expressions;

internal static class Reports
{
    private enum Board { Tied }
    private enum Order { AB, BA }

    public static IEnumerable<object> Models()
    {
        // The report starts with 12 units. One more row carries 3 units.
        static object Define(string name, Expression<Func<int, int, int, int, NoCommand, bool>> rule)
            => Contract.Define<int, int, int, NoCommand>(name, 12, [12], [1439, 1440, 1441],
                [12, 15], [NoCommand.None], (total, minute) => true, rule);

        Expression<Func<int, int, int, int, NoCommand, bool>> weak =
            (total, minute, next, result, _) => next == total &&
                (result == (minute < 1440 ? total + 3 : total) || (minute == 1440 && result == total + 3));

        yield return Define("report.weak", weak);
        yield return Define("report.strict", weak.And((total, minute, next, result, _) =>
            minute != 1440 || result == total));

        yield return Contract.Define<int, Board, Order, NoCommand>("report.ties", 12,
            [12], [Board.Tied], Enum.GetValues<Order>(), [NoCommand.None],
            (s, q) => true, (s, q, next, order, _) => next == s && (order == Order.AB || order == Order.BA));

        yield return Contract.Define<bool, int, int, NoCommand>("report.cache", false,
            [false, true], [1439, 1440, 1441], [12, 15], [NoCommand.None],
            (cached, minute) => true,
            (cached, minute, nextCached, result, _) => result == (minute < 1440 ? 15 : 12));
    }
}
