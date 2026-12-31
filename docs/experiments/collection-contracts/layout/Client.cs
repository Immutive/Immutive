#if VALUE
using Immutive.ValueCollections;
#endif
#if ORDER
using Immutive.Collections;
#endif

namespace Study;

#if VALUE && ORDER
public static class BothClient
{
    public static (int, int) Match(IValueSequence<string> values, ISortedSequence<string> ordered, string key)
        => (values.Count(v => values.ElementComparer.Equals(v, key)),
            ordered.UpperBound(key) - ordered.LowerBound(key));
}
#elif VALUE
public static class ValueClient
{
    public static int Match(IValueSequence<string> values, string key)
        => values.Count(v => values.ElementComparer.Equals(v, key));
}
#else
public static class OrderClient
{
    public static int Match(ISortedSequence<string> ordered, string key)
        => ordered.UpperBound(key) - ordered.LowerBound(key);
}
#endif
