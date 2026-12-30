using System.Collections.Immutable;

public static class Client
{
    public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order, bool> save) =>
        App.Replace(before, lines, save);

    public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory, bool> save) =>
        App.Apply(before, selectA, save);
}
