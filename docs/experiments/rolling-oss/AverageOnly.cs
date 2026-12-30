using System.Numerics;

// This comparison computes only the mean for these finite observations.
// The 100 positive Int32 values sum exactly in a double. The real-valued
// version can lose precision when adding and removing old observations.
internal sealed class AverageOnly<T>(int capacity) where T : INumber<T>
{
    private readonly T[] values = new T[capacity];
    private int next;
    private int count;
    private double sum;

    internal double Push(T value)
    {
        sum -= double.CreateChecked(values[next]);
        values[next] = value;
        sum += double.CreateChecked(value);
        if (count < capacity) count++;
        if (++next == capacity) next = 0;
        return sum / count;
    }
}
