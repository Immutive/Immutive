using Immutive.ValueCollections;

IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode())
    throw new InvalidOperationException("List equality failed.");

var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Peak", 120);
var before = builder.Build();
builder["peak"] = 135;
var after = builder.Build();
if (before["peak"] != 120 || after["Peak"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
