namespace Vendor;

// Opaque to the consumer. Its output and failure policy can change between calls.
public sealed class Supplier<T>(Func<string, decimal, double, T> make)
{
    public int Calls { get; private set; }
    public bool Open { get; set; } = true;
    public decimal Surcharge { get; set; }

    public T Quote(string code)
    {
        Calls++;
        if (!Open) throw new InvalidOperationException("Market closed");
        return make(code, 1m + Surcharge, 0);
    }
}
