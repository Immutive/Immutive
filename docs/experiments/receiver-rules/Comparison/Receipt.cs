// Receipt<T> from Immutive #303 / #380, Lab/Receipt.cs at 1386b5d43198abf167a998184d557b1db03ea2c1fde8155a6b163e0fec3c9a78.
// https://github.com/Immutive/Immutive/blob/1386b5d43198abf167a998184d557b1db03ea2c1fde8155a6b163e0fec3c9a78/docs/experiments/derived-observations/Lab/Receipt.cs
// T is the immutable answer the person saw, with equality matching that promise.
// Keep a separate receipt on each branch. Observe once per visible revision.
internal sealed class Receipt<T>
{
    private readonly T confirmed;
    private readonly long tick;
    private readonly long? expiry;
    private readonly bool matches;
    public bool EverChanged { get; }
    public bool HistoryComplete { get; }

    private Receipt(T confirmed, long tick, long? expiry, bool matches, bool changed, bool complete) =>
        (this.confirmed, this.tick, this.expiry, this.matches, EverChanged, HistoryComplete) =
        (confirmed, tick, expiry, matches, changed, complete);

    public static Receipt<T> Confirm(T answer, long at = 0, long? expiresAt = null)
    {
        if (expiresAt < at) throw new ArgumentOutOfRangeException(nameof(expiresAt));
        return new(answer, at, expiresAt, true, false, true);
    }

    // Set complete to false if intervening visible answers may have been missed.
    public Receipt<T> Observe(T answer, long at, bool complete = true)
    {
        if (at < tick) throw new ArgumentOutOfRangeException(nameof(at));
        bool same = EqualityComparer<T>.Default.Equals(confirmed, answer);
        return new(confirmed, at, expiry, same, EverChanged || !same, HistoryComplete && complete);
    }

    public bool CanReuse(long now, bool everyStep = false)
    {
        if (now < tick) throw new ArgumentOutOfRangeException(nameof(now));
        return matches && !(now >= expiry) && (!everyStep || (HistoryComplete && !EverChanged));
    }
}
