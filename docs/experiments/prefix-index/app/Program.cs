using Immutive.PrefixSums;

if (args is ["--measure", string csv])
{
    Benchmarks.Run(csv);
    return;
}

// The opening stock and every later movement count as one entry.
var stock = PrefixSumIndex.Create([8, -9, 5]);
Console.WriteLine(stock.IndexOfFirstOutside(0, 10)); // 1
var revised = stock.SetItem(1, -3);
Console.WriteLine(revised.IndexOfFirstOutside(0, 10)); // -1
Console.WriteLine(revised.Total); // 10

// Cents. The final balance alone hides a temporary overdraft.
var ledger = PrefixSumIndex.Create([500, -800, 600]);
Console.WriteLine(ledger.IndexOfFirstOutside(-200, Int128.MaxValue)); // 1
Console.WriteLine(ledger.SetItem(0, 600).CheckedSum()); // 400

Checks.Run();
