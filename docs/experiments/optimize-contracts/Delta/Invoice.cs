using System.Linq;
using Immutive.Purity;
using Immutive.ValueCollections;

public static class Invoice
{
    [Pure]
    public static int Points(int value) => value / 100;

    public static long Total(ValueList<int> rows) => rows.Sum(x => (long)Points(x));

    public static long Edit(ref ValueList<int> rows, int index, int value)
    {
        rows = rows.SetItem(index, value);
        return Total(rows);
    }
}
