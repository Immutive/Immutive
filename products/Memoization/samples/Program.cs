using Immutive.Memoization;

// One calculation per currency and pricing rule. Both branches share unchanged lines.
var frame = new Item(100);
var wheel = new Item(20);
var pair = new Item(0, wheel, wheel);
var order = new Item(0, frame, pair);
var discount = order with { Left = frame with { Cents = 90 } };
var upgrade = order with { Right = new Item(50) };

var totals = new Totals();
foreach (var (version, expected, visits) in new[]
{
    (order, 140L, 4), (discount, 130L, 6), (upgrade, 150L, 8), (order, 140L, 8)
})
{
    if (totals.Get(version) != expected || Sum(version) != expected || totals.Visits != visits)
        throw new InvalidOperationException("Incorrect total or missed sharing.");
    Console.WriteLine($"Total {expected}, nodes computed so far {visits}");
}

static long Sum(Item? item) =>
    item is null ? 0 : checked(item.Cents + Sum(item.Left) + Sum(item.Right));

// Reuse a report for the same document, or across reloads of identical text.
var document = new Document("one\ntwo");
var reload = document with { Text = new string(document.Text.AsSpan()) };
var byDocument = Memoize.ByIdentity<Document, Report>(d => Analyze(d.Text));
var byText = Memoize.ByValue<string, Report>(Analyze, StringComparer.Ordinal, capacity: 32);
var first = byDocument.Get(document);
var second = byText.Get(document.Text);
if (ReferenceEquals(document.Text, reload.Text) ||
    !ReferenceEquals(first, byDocument.Get(document)) ||
    ReferenceEquals(first, byDocument.Get(reload)) ||
    !ReferenceEquals(second, byText.Get(reload.Text)) ||
    first != Analyze(document.Text) || second != Analyze(reload.Text) || second.Lines != 2)
    throw new InvalidOperationException("Unexpected report or reuse across a reload.");
Console.WriteLine($"Lines after reload {second.Lines}");

static Report Analyze(string text)
{
    int lines = 0;
    foreach (var line in text.AsSpan().EnumerateLines()) lines++;
    return new Report(lines);
}

sealed record Document(string Text);
sealed record Report(int Lines);
sealed record Item(long Cents, Item? Left = null, Item? Right = null);

sealed class Totals
{
    private readonly IdentityMemo<Item, long> memo;

    public Totals() => memo = Memoize.ByIdentity<Item, long>(Calculate);

    // Instrumentation for this single-threaded example only.
    public int Visits { get; private set; }

    public long Get(Item? item) => item is null ? 0 : memo.Get(item);

    private long Calculate(Item item)
    {
        Visits++;
        return checked(item.Cents + Get(item.Left) + Get(item.Right));
    }
}
