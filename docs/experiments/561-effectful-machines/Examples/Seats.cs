using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using Trial;

// Only Invariants owns the allowed count. Reuse its actual generated factory.
[GenerateInvariantFactory]
public sealed partial record Seats
{
    [Range(0, 2)] public int Reserved { get; }
}

enum SeatCommand { Reserve, Cancel }
readonly record struct IssueTicket(int Number);

static class Seating
{
    // Small adapter needed for rc.3's text-based rejection.
    static Decision<Seats> Change(int requested) =>
        Seats.TryCreate(requested, out var next, out var violations)
            ? Decision<Seats>.Accept(next)
            : Decision<Seats>.Reject(violations[0].Code);

    public static void Run()
    {
        var seats = Machine.Define<Seats, SeatCommand, IssueTicket>(Seats.Create(0))
            .On(SeatCommand.Reserve, s => Change(s.Reserved + 1),
                effect: next => new IssueTicket(next.Reserved))
            .On(SeatCommand.Cancel, s => Change(s.Reserved - 1));
        var model = seats.Explore(3);
        var rules = model.EveryStep((s, input, result) =>
        {
            bool reserve = input == SeatCommand.Reserve;
            bool allowed = reserve ? s.Reserved < 2 : s.Reserved > 0;
            if (!allowed) return !result.Accepted && result.State == s && result.Error == "RangeAttribute";
            return result.Accepted && result.State.Reserved == s.Reserved + (reserve ? 1 : -1)
                && (reserve ? result.Effect.Value.Number == result.State.Reserved
                            : result.Effect.Kind == IntentKind.Local);
        });
        if (model.StateCount != 3 || rules.Verdict != Verdict.Satisfied ||
            model.CanReachFromEveryState(s => s.Reserved == 0).Verdict != Verdict.Satisfied)
            throw new InvalidOperationException("Invariants integration failed");
        Console.WriteLine($"Invariants: {model.StateCount} states, {model.TransitionCount} steps. Rejected without sending on both boundaries.");
    }
}
