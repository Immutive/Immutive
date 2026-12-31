using Immutive.ValueCollections;

static class Client
{
    public static void Main()
    {
        Console.WriteLine($"contract={typeof(IValueList<>).Assembly.GetName().Name}");
#if EXPLICIT
        IValueList<string> literal = new ValueArray<string>(["L", "R"]);
#else
        IValueList<string> literal = ["L", "R"];
#endif
        if (literal is not ValueArray<string> || literal.Count != 2) throw new Exception();
        var function = typeof(ExternalList<>).Assembly.GetReferencedAssemblies();
        Console.WriteLine($"wrapper={(function.Any(a => a.Name == "Immutive.ValueCollections") ? "runtime" : "contracts")}");
        var cmp = StringComparer.OrdinalIgnoreCase;
        IValueList<string> a = new ValueArray<string>(["A", "B"], cmp);
        IValueList<string> b = new ValueList<string>(["a", "B"], cmp);
        IValueList<string> c = new ExternalList<string>(b);
        IValueList<string>[] snapshots = [a, b, c];
        foreach (var x in snapshots)
        {
            foreach (var y in snapshots)
                if (!x.Equals(y) || !y.Equals(x) || x.GetHashCode() != y.GetHashCode())
                    throw new Exception("Equality or hashing");
            if (x.Equals(new ValueArray<string>(["A", "B"], StringComparer.Ordinal)))
                throw new Exception("Distinct comparer merged");
            var revised = x.SetItem(1, "C").AddRange(["D", "E"]);
            if (x[1] != "B" || !ReferenceEquals(cmp, revised.ElementComparer) ||
                !revised.SequenceEqual([x[0], "C", "D", "E"])) throw new Exception("Update");
        }
        Console.WriteLine("equality=9/9 comparer=3/3 updates=3/3");
    }
}
