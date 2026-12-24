using System.Globalization;
#if MISUSE
using Immutive.ValueCollections;
#endif

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Oracle.Run();
DomainCases.Run();
Interop.Run();
Composition.Run();
if (args is ["thresholds", var rounds, var path]) ThresholdBench.Run(int.Parse(rounds), path);
else if (args.Length != 0) Bench.Run(args);

#if MISUSE
var sorted = ValueSortedSequence<int>.FromSorted([1, 2, 2]);
IValueList<int> list = sorted;
IValueSortedSet<int> set = sorted;
sorted.Insert(0, 3);
IValueSequence<int> plain = new ValueArray<int>([3, 1]);
plain.LowerBound(1);
#endif
