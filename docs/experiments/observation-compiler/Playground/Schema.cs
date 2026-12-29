[AttributeUsage(AttributeTargets.Class)]
internal sealed class ObserveAttribute : Attribute;

internal readonly record struct Condition<T>(Schema<T> Owner, int Id)
{
    public string Name => Owner.Names[Id];
}

internal sealed class Schema<T>(string[] names, int[] signatures, T[] examples, int cells, Func<T, int> classify)
{
    public string[] Names { get; } = names;
    public int[] Signatures { get; } = signatures;
    public T[] Examples { get; } = examples;
    public int Cells { get; } = cells;
    public int Classify(T item) => classify(item);
    public Condition<T> this[int id] => new(this, id);
}
