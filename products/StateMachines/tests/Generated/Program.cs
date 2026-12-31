using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;

// The generated class knows nothing about either business domain.
var actual = new ReceiverContract(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
var overclaim = actual with { Retention = TimeSpan.FromHours(72) };
var assumptions = new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, true);

Test(new Operation<Device.Station, Device.Release, Device.Dispense>(
    new(new(8), Device.Decide), "device/v1", assumptions, Guarantee.AtMostOnce), new Device.Release(3, true));
Test(new Operation<Import.Totals, Import.Batch, Import.Append>(
    new(new(3, 10), Import.Decide), "import/v1", assumptions, Guarantee.AtMostOnce), new Import.Batch(3, 4, 5, 6));

void Test<S, I, E>(Operation<S, I, E> op, I input)
    where S : notnull where I : notnull where E : notnull
{
    try
    {
        ReplayRegression.Check(op, input, overclaim, actual);
        throw new InvalidOperationException("Regression missed an unsafe declaration");
    }
    catch (InvalidOperationException ex) when (ex.Message == "duplicate application") { }

    ReplayRegression.Check(op, input, actual, actual);
    Console.WriteLine($"{op.Definition}: generated test caught the overclaim, truthful contract passed.");
}
