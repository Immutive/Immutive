using Catalog;
using Immutive.Interning;

var batch = InterningContext.CreateStrong();
var first = batch.Intern(new Quote("A", new Price("USD", 1.00m)));
var again = batch.Intern(new Quote("A", new Price("USD", 1.00m)));
var other = batch.Intern(new Quote("B", new Price("USD", 1.00m)));
var revised = batch.Intern(first with { Price = new Price("USD", 1.0m) });

if (!ReferenceEquals(first, again) || ReferenceEquals(first, other) ||
    !ReferenceEquals(first.Price, other.Price) || ReferenceEquals(first, revised) ||
    first != revised)
    throw new InvalidOperationException("Incorrect quote sharing or decimal scale.");

Console.WriteLine("Shared quote and price. Different scales preserved.");
