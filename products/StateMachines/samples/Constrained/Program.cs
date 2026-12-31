using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision;

var sales = new Transition<Screening, Request, UpdateDisplay>(
    Screening.Create(Booked: 1, Capacity: 2), (show, request) =>
    {
        if (request is not (Request.Book or Request.Cancel)) return Reject("Unknown request");
        int booked = show.Booked + (request == Request.Book ? 1 : -1);
        if (!Screening.TryCreate(booked, show.Capacity, out var next, out var errors))
            return Reject(errors[0].Code);
        return Accept(next, new UpdateDisplay(next.Capacity - next.Booked));
    });

var counter = sales.Start();
foreach (var request in new[] { Request.Book, Request.Book, Request.Cancel })
{
    var result = counter.Handle(request);
    Console.WriteLine($"{request} v{result.Version} {result.Error ?? "OK"}");
    foreach (var command in result) Console.WriteLine($"Free seats {command.FreeSeats}");
}

var requests = Enum.GetValues<Request>();
var model = sales.Explore(requests, maxStates: 3);
var check = model.EveryStep(ServesCustomers);
if (model.StateCount != 3 || model.TransitionCount != 6 || check.Verdict != Verdict.Satisfied)
    throw new InvalidOperationException("Check the seat counts, decisions and display updates.");
Console.WriteLine($"{model.StateCount} states, {model.TransitionCount} steps, {check.Verdict}");

// Rejecting every request also prevents overbooking.
var closed = new Transition<Screening, Request, UpdateDisplay>(sales.Initial, (_, _) => Reject("Closed"));
var blocked = closed.Explore([Request.Book], maxStates: 1);
var capacity = blocked.Always(show => show.Booked <= show.Capacity);
var service = blocked.EveryStep(ServesCustomers);
if (capacity.Verdict != Verdict.Satisfied || service.Verdict != Verdict.Violated ||
    service.Trace is not [Request.Book])
    throw new InvalidOperationException("Expected the first booking to expose the closed counter.");
Console.WriteLine($"Closed counter, capacity {capacity.Verdict}, service {service.Verdict} on {service.Trace[0]}");

// Derive the expected decision from availability, independently of TryCreate.
static bool ServesCustomers(Screening before, Request request, StepResult<Screening, UpdateDisplay> step)
{
    int free = before.Capacity - before.Booked;
    bool allowed = request == Request.Book ? free > 0 : before.Booked > 0;
    if (!allowed)
        return !step.Accepted && step.State == before && step.Error == "SeatLimit" && step.Commands.IsEmpty;

    int expectedFree = request == Request.Book ? free - 1 : free + 1;
    return step.Accepted && step.State.Capacity == before.Capacity &&
        step.State.Capacity - step.State.Booked == expectedFree &&
        step.Commands is [var display] && display.FreeSeats == expectedFree;
}
