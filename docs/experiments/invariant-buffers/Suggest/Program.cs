using static Immutive.Invariants.InvariantQuery;

if (args.Length != 4 ||
    !int.TryParse(args[0], out int wanted) || wanted is < 1 or > 100 ||
    !int.TryParse(args[1], out int attempts) || attempts is < 0 or > 100 ||
    !int.TryParse(args[2], out int stock) || stock < 0 ||
    !int.TryParse(args[3], out int budget) || budget < 0)
{
    Console.Error.WriteLine("Usage: dotnet run --project Suggest -- <quantity 1..100> <checks 0..100> <stock> <budget>");
    return 2;
}

Order? Accept(int n) =>
    Order.TryCreate(n, stock, 395, budget, 3, out var order, out _) ? order : null;

var offer = Scan(Integers(1, 100, nearestTo: wanted), Accept, attempts, maxMatches: 1);
Console.WriteLine($"checked={offer.CheckedCount} complete={offer.IsComplete}");
if (offer.IsFeasible == true)
{
    var order = offer.Matches[0].Model;
    Console.WriteLine($"quantity={order.Quantity} cost={order.Quantity * order.Price}");
}
else Console.WriteLine(offer.IsComplete ? "none in 1..100" : "unknown");
return 0;
