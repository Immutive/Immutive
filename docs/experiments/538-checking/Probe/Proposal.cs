using Immutive.StateMachines;

internal static class Proposal
{
    public enum State
    {
        Draft,
        Approved,
        Published
    }

    public static StateMachine<State, Command> Create() =>
        new StateMachine<State, Command>(State.Draft, Decide);

    public static bool Published(State state) => state == State.Published;

    private static Decision<State> Decide(State state, Command command) =>
        (state, command) switch
        {
            (State.Published, _) => Decision<State>.Reject("The report is already published."),
            (_, Command.Edit) => Decision<State>.Accept(State.Draft),
            (State.Draft, Command.Approve) => Decision<State>.Accept(State.Approved),
            (State.Approved, Command.Approve) => Decision<State>.Reject("The current content is already approved."),
            (State.Approved, Command.Publish) => Decision<State>.Accept(State.Published),
            (State.Draft, Command.Publish) => Decision<State>.Reject("Publication requires approval."),
            _ => Decision<State>.Reject("Unknown state or command.")
        };
}
