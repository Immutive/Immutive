using Immutive.ValueCollections;

// Compare contents across different list representations.
// 異なる内部表現のListを内容で比較する。
IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode())
    throw new InvalidOperationException("List equality failed.");

// Keep the key comparison policy across snapshots.
// スナップショット間でキーの比較規則を維持する。
var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Item", 120);
// Build preserves the builder for subsequent edits.
// Build後もBuilderを再編集できる。
var before = builder.Build();
builder["item"] = 135;
var after = builder.Build();
if (before["item"] != 120 || after["Item"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
