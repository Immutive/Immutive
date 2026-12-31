using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

var transition = new Transition<int, int, string>(
    initial: 2,
    decide: (count, delta) => delta switch
    {
        1 when count == 2 => new(3, "Limit reached"),
        1 or -1 => new(count + delta),
        _ => Decision<int, string>.Reject("Use +1 or -1.")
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
var check = model.EveryCommand((before, delta, _) => before + delta == 3);
Console.WriteLine(check.Verdict);
