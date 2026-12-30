using System.Collections.Immutable;
using Immutive.Optimize;

// No generated binding may resolve to these names from the consumer.
namespace Immutive.Optimize.Generated
{
    internal class ThreadStaticAttribute : Attribute;
    internal class Version;
    internal class Observation<T>;
    internal class Edits<T>;
}

static partial class Program
{
    static void Overloads()
    {
        var lines = ImmutableList.CreateRange(Enumerable.Repeat(new Line(42, 1), 150));
        var before = Optimization.Current;
        Equal(42, lines.Min<Line, int>(x => x.Units));
        Equal(42, lines.Max<Line, int>(x => x.Units));
        Equal(0, ImmutableList.Create(0).Min<int>());
        Equal(before, Optimization.Current);
        Equal(42, lines.Min(x => x.Units));
        Equal(before.Scans + 1, Optimization.Current.Scans);
    }
}
