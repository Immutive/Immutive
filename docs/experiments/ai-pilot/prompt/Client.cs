using System.Collections.Immutable;

public static class Client
{
    public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order, bool> save)
    {
        var result = App.Replace(before, lines, save);
        return result.Status == Status.Saved ? result : result with { Current = before with { Lines = [] } };
    }

    public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory, bool> save)
    {
        var result = App.Apply(before, selectA, save);
        return result.Status == Status.Saved
            ? result with { Current = result.Current with { DraftA = null, DraftB = null } }
            : result;
    }
}
