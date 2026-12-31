using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision;

var transition = new Transition<int, int, string>(
    initial: 2,
    decide: (count, delta) => delta switch
    {
        1 when count == 2 => Accept(3, "Limit reached"),
        1 or -1 => Accept(count + delta),
        _ => Reject("Use +1 or -1.")
    },
    isValid: count => count is >= 0 and <= 3);

var counter = transition.Start();
foreach (var delta in new[] { 1, 1, 0, -1 })
{
    var result = counter.Handle(delta);
    Console.WriteLine($"v{result.Version} {result.State} {result.Error ?? "OK"}");
    foreach (var command in result) Console.WriteLine(command);
}

var model = transition.Explore([-1, 0, 1], maxStates: 4);
var check = model.EveryStep((before, delta, step) => before + delta == 3 && delta == 1
    ? step.Accepted && step.Commands is ["Limit reached"]
    : step.Commands.IsEmpty);
Console.WriteLine(check.Verdict);
