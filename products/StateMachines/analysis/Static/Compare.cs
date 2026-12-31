using System;
using System.Collections.Generic;
using Immutive.StateMachines;
using Operations;

// Run the original decisions through the public API alongside their analysis-only
// value tuple projections. The two functions share the very same record types.
int accepted = 0, rejected = 0;
void Compare<S, I, E>(S state, I input, Func<S, I, Decision<S, E>> actual,
                      Func<S, I, (S State, E Effect, string? Error)> projection)
    where S : notnull where I : notnull where E : notnull
{
    var outcome = new Transition<S, I, E>(state, actual).Step(state, input);
    var expected = projection(state, input);
    if (outcome.Accepted != (expected.Error == null) || outcome.Error != expected.Error
        || !EqualityComparer<S>.Default.Equals(outcome.State, expected.State)
        || (outcome.Accepted && (outcome.Commands is not [var command] ||
            !EqualityComparer<E>.Default.Equals(command, expected.Effect)))
        || (!outcome.Accepted && !outcome.Commands.IsEmpty))
        throw new InvalidOperationException($"Projection mismatch for {state}, {input}");
    if (outcome.Accepted) accepted++;
    else rejected++;
}

foreach (int row in new[] { -1, 0, 1, 2 })
foreach (int quantity in new[] { -1, 0, 1, 4, 5, 6, 100, 101 })
    Compare<Edit.Order, Edit.Change, Edit.SaveOrder>(
        new(4, 50, new(5, new(2, 10), new(1, 5))), new(4, row, quantity), Edit.Decide, Edit.Projected);

foreach (int stock in new[] { 0, 1, 8, int.MaxValue })
foreach (int amount in new[] { -1, 0, 1, 3, 8, 9, int.MaxValue })
foreach (bool closed in new[] { false, true })
    Compare<Device.Station, Device.Release, Device.Dispense>(
        new(stock), new(amount, closed), Device.Decide, Device.Projected);

foreach (int offset in new[] { 0, 3, int.MaxValue })
foreach (long sum in new[] { 0L, long.MaxValue - 15, long.MaxValue })
foreach (int value in new[] { -1, 0, 4, int.MaxValue })
    Compare<Import.Totals, Import.Batch, Import.Append>(
        new(offset, sum), new(3, value, 5, 6), Import.Decide, Import.Projected);

foreach (int revision in new[] { 6, 7, 8 })
for (int paid = -1; paid <= 5; paid++)
for (int shipped = -1; shipped <= 5; shipped++)
    Compare<Report.Catalog, Report.Inputs, Report.Publish>(
        new(6), new(new(1, 7, 4, paid), new(1, revision, 4, shipped)), Report.Decide, Report.Projected);

Console.WriteLine($"Projection agreed on {accepted + rejected} examples ({accepted} accepted, {rejected} rejected).");
