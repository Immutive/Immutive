using System.Linq.Expressions;

internal static class Printer
{
    private enum Stage { Ready, Waiting, Unconfirmed, Done }
    private enum Request { Print, Timeout, Retry, Ack }
    private enum Reply { Pending, Completed }
    private enum Command { None, SendLabel, ReadStatus }

    public static IEnumerable<object> Models()
    {
        static object Define(string name, Expression<Func<Stage, Request, Stage, Reply, Command, bool>> rule)
            => Contract.Define<Stage, Request, Reply, Command>(name, Stage.Ready,
                Enum.GetValues<Stage>(), Enum.GetValues<Request>(), Enum.GetValues<Reply>(), Enum.GetValues<Command>(),
                (s, q) => (s == Stage.Ready && q == Request.Print) ||
                    (s == Stage.Waiting && (q == Request.Timeout || q == Request.Ack)) ||
                    (s == Stage.Unconfirmed && q == Request.Retry), rule);

        Expression<Func<Stage, Request, Stage, Reply, Command, bool>> weak =
            (s, q, next, reply, send) =>
                reply == (q == Request.Ack ? Reply.Completed : Reply.Pending) &&
                (q == Request.Print ? next == Stage.Waiting && send == Command.SendLabel :
                 q == Request.Timeout ? next == Stage.Unconfirmed && send == Command.None :
                 q == Request.Retry ? next == Stage.Waiting &&
                    (send == Command.SendLabel || send == Command.ReadStatus) :
                 next == Stage.Done && send == Command.None);

        yield return Define("printer.weak", weak);
        yield return Define("printer.strict", weak.And((s, q, next, reply, send) =>
            q != Request.Retry || send == Command.ReadStatus));
    }
}
