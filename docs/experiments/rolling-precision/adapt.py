"""Use the original ordered cases and timing loops with only two package adapters."""
from pathlib import Path

p = Path("Program.cs")
old = p.read_text()
header = """using System.Diagnostics;
using System.Globalization;
using Immutive.RollingStatistics;
using Stats = Immutive.RollingStatistics.WindowStatistics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string[] arms = ["real", "tick"];
static Func<double, Stats> Make(string name, int width)
{
    if (name == "real") return new DoubleWindow(width).Push;
    if (name != "tick") throw new ArgumentException();
    var window = new Int32Window(width);
    return sample => window.Push(checked((int)sample));
}
"""
checks = old[old.index("static string Hex"):old.index('if(args[0]=="limits")')]
timing = old[old.index('if(args[0]!="time")'):]
p.write_text(header + checks.replace("(m,v,l,h)", "(_,m,v,l,h)") +
             timing.replace("s.Variance+s.Min+s.Max", "s.SampleVariance+s.Minimum+s.Maximum"))
