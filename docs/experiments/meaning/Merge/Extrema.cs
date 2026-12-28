// Bounds on the shift of one margin over *all* subsets of accepted peers.
internal struct Extrema
{
    public long Low, High;
    public readonly bool Unchanged => Low == 0 && High == 0;
    public void Add(long shift)
    {
        if (shift < 0) Low += shift;
        else High += shift;
    }
}
