using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Oracle.Run();
Examples.Run();
int rounds = args.Length == 0 ? 0 : int.Parse(args[0]);
using var csv = args.Length == 2 ? File.CreateText(args[1]) : TextWriter.Null;
csv.WriteLine("n,source,operation,implementation,round,iterations,ns,allocated_B,live_B");
foreach (int n in new[] { 32, 4096, 65536 })
    foreach (bool grid in new[] { false, true })
        Workload.Run(n, grid, rounds, csv);

#if MISUSE
// The negative compile test must fail at all three calls.
LinearSeries.Create(SortedAxis.Copy([1, 1]), [1, 2]);
UniformAxis changed = UniformAxis.Create(0, 1, 3).With(1, 1.5);
_ = new SortedAxis([2, 1], false);
#endif
