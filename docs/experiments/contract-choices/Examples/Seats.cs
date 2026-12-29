using System.Linq.Expressions;

internal static class Seats
{
    public static IEnumerable<object> Models()
    {
        static object Define(string name, Expression<Func<int, bool, int, bool, NoCommand, bool>> rule)
            => Contract.Define<int, bool, bool, NoCommand>(name, 2, [2, 1, 0], [true, false],
                [true, false], [NoCommand.None], (free, reserve) => true, rule);

        Expression<Func<int, bool, int, bool, NoCommand, bool>> weak =
            (free, reserve, next, accepted, _) =>
                next == (accepted ? (reserve ? free - 1 : free + 1) : free) &&
                (accepted == (reserve ? free > 0 : free < 2) || (reserve && free == 1));
        var strict = weak.And((free, reserve, next, accepted, _) => !reserve || free != 1 || accepted);
        var wrong = weak.And((free, reserve, next, accepted, _) => !reserve || free != 1 || !accepted);

        yield return Define("seats.weak", weak);
        yield return Define("seats.strict", strict);
        yield return Define("seats.wrong", wrong);
        yield return Define("seats.contradiction", strict.And(wrong));
    }
}
