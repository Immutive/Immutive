using System.Numerics;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

// Even a booking system that never overbooks can leave guests unable to cancel.
internal static class Booking
{
    [Flags]
    private enum Guests { None = 0, Ada = 1, Ben = 2, Cy = 4 }
    private enum Action { Reserve, Cancel }
    private readonly record struct Request(Action Action, Guests Guest)
    {
        public override string ToString() => $"{Action} {Guest}";
    }

    private static int Count(Guests booked) => BitOperations.PopCount((uint)booked);

    private static StateMachine<Guests, Request> Create(bool blockCancellationWhenFull) =>
        new(Guests.None, (booked, request) =>
        {
            if (request.Action == Action.Reserve)
            {
                if (booked.HasFlag(request.Guest)) return Decision<Guests>.Reject("Already booked.");
                if (Count(booked) == 2) return Decision<Guests>.Reject("Full.");
                return Decision<Guests>.Accept(booked | request.Guest);
            }
            if (!booked.HasFlag(request.Guest)) return Decision<Guests>.Reject("No reservation.");
            if (blockCancellationWhenFull && Count(booked) == 2) return Decision<Guests>.Reject("Full.");
            return Decision<Guests>.Accept(booked & ~request.Guest);
        });

    internal static void Run()
    {
        Guests[] guests = [Guests.Ada, Guests.Ben, Guests.Cy];
        var requests = (from action in Enum.GetValues<Action>()
                        from guest in guests select new Request(action, guest)).ToArray();

        var model = Create(blockCancellationWhenFull: false).Explore(requests, maxStates: 8);
        var rules = model.EveryStep((before, request, result) =>
        {
            bool hasSeat = before.HasFlag(request.Guest);
            bool allowed = request.Action == Action.Cancel ? hasSeat : !hasSeat && Count(before) < 2;
            // A successful request changes just this guest's membership.
            return result.Accepted == allowed &&
                (before ^ result.State) == (allowed ? request.Guest : Guests.None);
        });
        var limit = model.Always(booked => Count(booked) <= 2);
        var full = model.CanReach(booked => Count(booked) == 2);
        var recovery = model.CanReachFromEveryState(booked => booked == Guests.None);
        if (!model.IsComplete || model.StateCount != 7 || model.TransitionCount != 42 ||
            rules.Verdict != Verdict.Satisfied || limit.Verdict != Verdict.Satisfied ||
            full.Verdict != Verdict.Satisfied || recovery.Verdict != Verdict.Satisfied)
            throw new InvalidOperationException("Booking rules failed or exploration was incomplete.");
        Console.WriteLine($"Booking: {model.StateCount} states, {model.TransitionCount} steps, recovery {recovery.Verdict}");

        var broken = Create(blockCancellationWhenFull: true);
        var mutant = broken.Explore(requests, maxStates: 8);
        var capacity = mutant.Always(booked => Count(booked) <= 2);
        var trapped = mutant.CanReachFromEveryState(booked => booked == Guests.None);
        var state = broken.Initial;
        foreach (var request in trapped.Trace)
            state = broken.Step(state, request).State;
        if (capacity.Verdict != Verdict.Satisfied || trapped.Verdict != Verdict.Violated ||
            trapped.Trace.Length != 2 || Count(state) != 2 || requests.Any(r => broken.Step(state, r).Accepted))
            throw new InvalidOperationException("Expected two reservations to leave no way out.");
        Console.WriteLine($"Blocked cancellation: capacity {capacity.Verdict}, " +
            $"recovery {trapped.Verdict} after {string.Join(" -> ", trapped.Trace)}");
    }
}
