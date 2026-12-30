using Immutive.StateMachines;

var edits = new History<int>(10, capacity: 20);
edits = edits.Record(12);
if (edits.Move(-1) is { } undo) edits = undo;

var proposal = edits.Record(8);
Console.WriteLine($"{edits.Current} {edits.CanRedo}");
Console.WriteLine($"{proposal.Current} {proposal.CanRedo}");
