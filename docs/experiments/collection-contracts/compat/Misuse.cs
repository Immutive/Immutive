using Immutive.ValueCollections;

static class Misuse
{
    public static void Check(IValueList<int> x, IValueList<int> y, ValueArray<int> z)
    {
        _ = x == y;
        x.Add(10);
        z.Add(10);
        z.ToValueList();
    }
}
