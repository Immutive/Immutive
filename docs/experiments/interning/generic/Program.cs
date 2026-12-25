using GenericProbe;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Checks.Run();
if (args is ["measure", var path]) Measurements.Run(path);
else if (args.Length != 0) throw new ArgumentException("Expected: measure <csv path>");
