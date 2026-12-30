using Immutive.ValueCollections;
using Product.Optimized;
using Set = Immutive.ValueCollections.ValueSortedSet<int>;

Checks.Run();
if (args.Contains("--check")) return;

const int size = 4096;
var catalog = new Set(Enumerable.Range(0, size));
int[] ids = [9, 98, 295, 731, 909, 1225, 2014, 3300];
int[][] mutable = [ids, [.. ids, size]];
ValueArray<int>[] array = [new(ids), new(mutable[1])];
Set requested = new(ids);
Set[] sparse = [requested, requested.Add(size)];
Set[] dense = [new(Enumerable.Range(0, size)), catalog.Remove(size - 1).Add(size)];
// Same immutable array guarantee as the short request, but 8 passes over the
// catalog. A tree probe is safe per element yet can lose to the original hash build.
var duplicates = new ValueArray<int>(Enumerable.Range(0, size * 8).Select(i => i % size));
var other = duplicates.SetItem(duplicates.Count - 1, size);
ValueArray<int>[] longArray = [duplicates, other];
Set[] differentSizes = [requested, catalog.Add(size)];

// The same six ordinary calls below are the sole interception sites.
// Control calls are also direct. The generator emits them outside its own input.
Measure.Run("sets-mutable", 192,
    i => Bit(Sites.PlainIsSupersetOf(catalog, mutable[i & 1])),
    i => Bit(Query.Covers(catalog, mutable[i & 1])),
    i => Bit(ArrayHand(catalog, mutable[i & 1])));
Measure.Run("sets-array", 192,
    i => Bit(Sites.PlainIsSupersetOf(catalog, array[i & 1])),
    i => Bit(Query.Covers(catalog, array[i & 1])),
    i => Bit(ArrayHand(catalog, array[i & 1].AsSpan())),fastRepeats:128);
Relations.DisableCostGuard = true;
Measure.Run("sets-array-long", 16,
    i => Bit(Sites.PlainIsSupersetOf(catalog, longArray[i & 1])),
    i => Bit(Query.Covers(catalog, longArray[i & 1])),
    i => Bit(ArrayHand(catalog, longArray[i & 1].AsSpan())));
Relations.DisableCostGuard = false;
Measure.Run("sets-array-guard", 16,
    i => Bit(Sites.PlainIsSupersetOf(catalog, longArray[i & 1])),
    i => Bit(Query.Covers(catalog, longArray[i & 1])),
    i => Bit(HashHand(catalog, longArray[i & 1].AsSpan())));
Measure.Run("sets-sparse", 192,
    i => Bit(Sites.PlainIsSupersetOf(catalog, sparse[i & 1])),
    i => Bit(Query.Covers(catalog, sparse[i & 1])),
    i => Bit(TreeHand(catalog, sparse[i & 1])),fastRepeats:128);
Measure.Run("sets-dense", 96,
    i => Bit(Sites.PlainIsSupersetOf(catalog, dense[i & 1])),
    i => Bit(Query.Covers(catalog, dense[i & 1])),
    i => Bit(TreeHand(catalog, dense[i & 1])));
Measure.Run("sets-size", 192,
    i => Bit(Sites.PlainSetEquals(catalog, differentSizes[i & 1])),
    i => Bit(Query.Same(catalog, differentSizes[i & 1])),
    i => Bit(catalog.Equals(differentSizes[i & 1])),fastRepeats:1024);
Measure.Run("sets-cold", 12,
    i => Bit(Sites.PlainIsSupersetOf(Build(), new Set(mutable[i & 1]))),
    i => Bit(Query.Covers(Build(), new Set(mutable[i & 1]))),
    i => Bit(TreeHand(Build(), new Set(mutable[i & 1]))));

static Set Build() => new(Enumerable.Range(0, size));
static long Bit(bool value) => value ? 1 : 0;

// Hand baselines know the concrete inputs, the comparison policy and safe enumeration.
static bool TreeHand(Set stock, Set request)
{
    if (request.Count >= stock.Count) return stock.Equals(request);
    foreach (int key in request) if (!stock.Contains(key)) return false;
    return true;
}

static bool ArrayHand(Set stock, ReadOnlySpan<int> request)
{
    foreach (int key in request) if (!stock.Contains(key)) return false;
    return true;
}

static bool HashHand(Set stock, ReadOnlySpan<int> request)
{
    var index = new HashSet<int>(stock.Count);
    foreach (int key in stock) index.Add(key);
    foreach (int key in request) if (!index.Contains(key)) return false;
    return true;
}

internal static class Query
{
    public static bool Covers(Set stock, IEnumerable<int> ids) => stock.IsSupersetOf(ids);
    public static bool StrictlyCovers(Set stock, IEnumerable<int> ids) => stock.IsProperSupersetOf(ids);
    public static bool Within(Set stock, IEnumerable<int> ids) => stock.IsSubsetOf(ids);
    public static bool StrictlyWithin(Set stock, IEnumerable<int> ids) => stock.IsProperSubsetOf(ids);
    public static bool Same(Set stock, IEnumerable<int> ids) => stock.SetEquals(ids);
    public static bool Any(Set stock, IEnumerable<int> ids) => stock.Overlaps(ids);
}
