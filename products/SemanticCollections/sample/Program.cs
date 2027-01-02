using Immutive.Collections;
using Immutive.SemanticCollections;
using Reports;

// The reporting DLL can be shared by applications with different storage choices.
if (typeof(Search).Assembly.GetReferencedAssemblies()
    .Any(reference => reference.Name == typeof(SortedSequence).Assembly.GetName().Name))
    throw new InvalidOperationException("The query now depends on a concrete implementation.");

var frames = SteppedSequence.Create(start: 0, step: 0.25, count: 9);
#if IGNORED_UPDATE
frames.WithValue(4, 1.125); // CA1806 with the sample's .editorconfig. The first matching frame is still 5.
#endif
var corrected = frames.WithValue(4, 1.125);
var scores = StoredSequence.Copy([90, 72, 60, 60, 45], descending: true, allowDuplicates: true);
if (!Search.HasCadence(frames.Slice(2, 4), 0.25)) throw new InvalidOperationException();
if (frames.LowerBound(1.0625) != 5 || corrected.LowerBound(1.0625) != 4)
    throw new InvalidOperationException();
Console.WriteLine($"Positions before and after correction: {frames.LowerBound(1.0625)}, {corrected.LowerBound(1.0625)}");
Check(frames, 1, 1.0625, 1);
Check(corrected, 1, 1.0625, 0);
Check(scores, 60, 72, 3);
Check(scores, 60, 60, 2);
#if MISUSE
Search.HasCadence(corrected, 0.25);
#endif

static void Check(ISortedSequence<double> source, double a, double b, int expected)
{
    int count = Search.CountInRange(source, a, b);
    if (count != expected) throw new InvalidOperationException();
    Console.WriteLine($"Matches from {a} to {b}: {count}");
}
