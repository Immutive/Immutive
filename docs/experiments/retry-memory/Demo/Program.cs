using System.Text.Json;
using RetryMemory;

static Receiver<int> Build(Goal<int> goal)
{
    var result = Synthesis.Find(goal, Boundary.Atomic, maxStates: 2);
    return result.Machine ?? throw new InvalidOperationException($"{result.Status} {result.Reason}");
}

var print = new Goal<int>(
    Initial: 0,
    Apply: count => count + 1,
    Safe: count => count <= 1,
    Complete: count => count == 1);

var receiver = Build(print);
Console.WriteLine($"Print states = {receiver.StateCount}");

var state = receiver.Initial;
void Deliver(Input input)
{
    var step = receiver.Handle(state, input);
    state = step.Next;
    Console.WriteLine($"{input} -> {step.Decision}, labels={state.Value}, memory={state.Memory}");
}

// The first send is delayed. The caller asks what to do.
Deliver(Input.Query);
Deliver(Input.Delivery); // The retry arrived. Its acknowledgement was lost.

// Simulate restoring the last atomic commit after a restart.
string saved = JsonSerializer.Serialize(state);
state = JsonSerializer.Deserialize<Snapshot<int>>(saved);
Deliver(Input.Query);
Deliver(Input.Delivery); // The original send finally arrived.

if (state.Value != 1) throw new InvalidOperationException("Expected one label.");

var replace = new Goal<int>(0, _ => 7, total => total <= 7, total => total == 7);
var once = replace with { CountExecutions = true };
Console.WriteLine($"Replace states = {Build(replace).StateCount}");
Console.WriteLine($"Replace once states = {Build(once).StateCount}");
