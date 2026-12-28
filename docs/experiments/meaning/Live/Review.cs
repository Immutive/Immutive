// A control desk holds two receipts. The full plan is immutable. A different
// ticket may inherit a receipt, but cannot be sent under another ticket's name.
internal readonly record struct Review
{
    private readonly Ticket? sound, picture;
    private Review(Ticket? sound, Ticket? picture) => (this.sound, this.picture) = (sound, picture);
    public Review Sound(Ticket t) => new(t, picture);
    public Review Picture(Ticket t) => new(sound, t);
    public int Retained(Ticket t) =>
        (sound?.SoundCue == t.SoundCue ? 1 : 0) | (picture?.PictureCut == t.PictureCut ? 2 : 0);
    public int Next(Ticket t) => Flow.Next(Retained(t));

    public Ticket? Rehearse(Ticket current)
    {
        if ((Next(current) & 4) == 0) return null;
        // Rebind only the checked projections to the CURRENT immutable ticket.
        return Flow.Start(current).Sound().Picture().GoLive().Finish();
    }
}

internal readonly record struct Exchange(int To, int Keep, bool Atomic)
{
    // One minute changes hands. Can the retained receipts also survive the two
    // intermediate versions, or is the exchange safe only as a single commit?
    public static IEnumerable<Exchange> Find(Ticket from, Extra pinned)
    {
        if ((pinned & ~from.Parts) != 0) throw new ArgumentException("Only existing extensions may be pinned");
        var rules = from.Rules;
        var receipts = new Review().Sound(from).Picture(from);
        for (int i = 0; i < 8; i++)
        {
            Extra proposed = (Extra)i;
            if ((proposed & pinned) != pinned ||
                !One(from.Parts & ~proposed) || !One(proposed & ~from.Parts)) continue;
            var next = Ticket.TryCreate(rules, proposed);
            if (next == null) continue;
            int keep = receipts.Retained(next);
            if (keep == 0) continue;
            bool CanPass(Extra middle) => Ticket.TryCreate(rules, middle) is { } t &&
                (receipts.Retained(t) & keep) == keep;
            yield return new(i, keep, !CanPass(from.Parts & proposed) && !CanPass(from.Parts | proposed));
        }

        static bool One(Extra set) => System.Numerics.BitOperations.IsPow2((uint)set);
    }
}
