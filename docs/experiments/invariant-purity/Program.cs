using System.Diagnostics;
using System.Text.Json;
using Immutive.Invariants;
using Probe;

// Independent oracle: compare exact decimal products, never divide or multiply two ints.
static List<string> Expected(int amount, int price, int q, int discount)
{
    var errors = new List<string>();
    if (q is < 1 or > 100) errors.Add("RangeAttribute:Quantity");
    if (discount is < 0 or > 100) errors.Add("RangeAttribute:Discount");
    if (q > 0 && amount >= 101m * q) errors.Add("Unit:Amount,Quantity");
    if ((decimal)price * q > 10_000) errors.Add("Total:Price,Quantity");
    return errors;
}

static void Check(bool accepted, (int, int, int, int)? actual, IReadOnlyList<Violation> errors,
                  (int, int, int, int) input, List<string> expected)
{
    var observed = errors.Select(e => e.Code + ":" + string.Join(",", e.Members));
    (int, int, int, int)? value = accepted ? input : null;
    if (accepted != (expected.Count == 0) || actual != value || !observed.SequenceEqual(expected))
        throw new Exception($"{input}: expected {string.Join(" ", expected)}, got {string.Join(" ", observed)}");
}

int count = 0, accepted = 0, divide = 0, quotient = 0, product = 0, lostDiscount = 0, wrapped = 0;
void Compare(int amount, int price, int q, int discount)
{
    count++;
    var input = (amount, price, q, discount);
    var expected = Expected(amount, price, q, discount);
    var ok = After.TryCreate(amount, price, q, discount, out var model, out var errors);
    Check(ok, model == null ? null : (model.Amount, model.Price, model.Quantity, model.Discount), errors, input, expected);
    if (ok) accepted++;
    if (After.Equivalent(amount, q) == expected.Contains("Unit:Amount,Quantity"))
        throw new Exception($"Conditional disagrees at {input}");
    if (After.Wrapped(price, q) == expected.Contains("Total:Price,Quantity")) wrapped++;

    bool minOverMinusOne = amount == int.MinValue && q == -1;
    bool wide = (decimal)price * q is < int.MinValue or > int.MaxValue;
    try
    {
        var oldOk = Before.TryCreate(amount, price, q, discount, out var old, out var oldErrors);
        if (q == 0 || minOverMinusOne || wide) throw new Exception($"Expected interruption at {input}");
        Check(oldOk, old == null ? null : (old.Amount, old.Price, old.Quantity, old.Discount), oldErrors, input, expected);
        return;
    }
    catch (DivideByZeroException) when (q == 0) { divide++; }
    catch (OverflowException) when (minOverMinusOne) { quotient++; }
    catch (OverflowException) when (wide) { product++; }
    if (expected.Contains("RangeAttribute:Discount")) lostDiscount++;
}

foreach (var q in new[] { 0, 1, 2, 99, 100, 101 })
foreach (var amount in new[] { int.MinValue, 0, 100, 101, 201, 202, 10_099, 10_100, int.MaxValue })
foreach (var price in new[] { int.MinValue, 0, 100, 101, 10_000, 10_001, 21_474_836, 21_474_837, int.MaxValue })
foreach (var discount in new[] { -1, 0, 100, 101 })
    Compare(amount, price, q, discount);
Compare(int.MinValue, 100, -1, -1);

// Time only the corrected factory. Use the same mix of valid and rejected inputs in both builds.
static int Run(int repeats)
{
    int checksum = 0;
    for (int i = 0; i < repeats; i++)
    {
        var ok = After.TryCreate(200, 101, (i & 3) switch { 0 => 2, 1 => 0, 2 => 1, _ => 100 },
                                 (i & 3) == 1 ? -1 : 0, out var value, out var errors);
        checksum += ok ? value!.Quantity : errors.Count;
    }
    return checksum;
}

const int repeats = 200_000;
Run(20_000);
long bytes = GC.GetAllocatedBytesForCurrentThread();
long start = Stopwatch.GetTimestamp();
int checksum = Run(repeats);
double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / repeats;
double allocation = (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)repeats;
if (checksum != repeats * 6 / 4) throw new Exception("Unexpected benchmark result");
Console.WriteLine(JsonSerializer.Serialize(new
    { count, accepted, divide, quotient, product, lostDiscount, wrapped, ns, allocation }));
