enum Proof { Bounds, PairSums, Exact }
enum Disclosure { YesNo, Reason, Remaining }
enum Code { Unset, Accepted, No, Red, Blue, Full }
enum Verdict { Safe, Conflict, Unknown, DifferentBase }
readonly record struct Reply(Code Code, long? Remaining = null)
{
    public bool Applied => Code == Code.Accepted;
}

readonly record struct Attempt
{
    public Room Origin { get; }
    public int Red { get; }
    public int Blue { get; }
    public Disclosure Show { get; }
    public Reply Reply { get; }

    internal Attempt(Room origin, int red, int blue, Disclosure show)
    {
        (Origin, Red, Blue, Show) = (origin, red, blue, show);
        Reply = Room.Decide((long)origin.Red + red, (long)origin.Blue + blue, show);
    }
}

// The domain rule is an ordered conjunction of affine margins >= 0.
// Failure reports the first broken rule unless the caller requested only No.
readonly record struct Room
{
    public int Red { get; }
    public int Blue { get; }

    private readonly record struct Margin(int R, int B, int Constant, Code Failure)
    {
        public long At(long red, long blue) => Constant + R * red + B * blue;
        public long Shift(Attempt e) => (long)R * e.Red + (long)B * e.Blue;
        public static Margin operator +(Margin a, Margin b) =>
            new(a.R + b.R, a.B + b.B, a.Constant + b.Constant, Code.No);
    }

    private const int Capacity = 10;
    private static readonly Margin Free = new(-1, -1, Capacity, Code.Full);
    private static readonly Margin[] Rules = [new(1, 0, 0, Code.Red), new(0, 1, 0, Code.Blue), Free];
    private static readonly Margin[] Cuts =
        [.. Rules, .. Rules.SelectMany((r, i) => Rules.Take(i).Select(s => r + s))];

    public Room(int red, int blue)
    {
        if (!Decide(red, blue, Disclosure.YesNo).Applied) throw new ArgumentOutOfRangeException();
        (Red, Blue) = (red, blue);
    }

    public Attempt Edit(int red = 0, int blue = 0, Disclosure show = Disclosure.Reason) =>
        new(this, red, blue, show);

    internal static Reply Decide(long red, long blue, Disclosure show)
    {
        foreach (var rule in Rules)
            if (rule.At(red, blue) < 0)
                return new(show == Disclosure.YesNo ? Code.No : rule.Failure);
        return new(Code.Accepted, show == Disclosure.Remaining ? Free.At(red, blue) : null);
    }

    // Bounds on the shift of one margin over *all* subsets of accepted peers.
    private struct Extrema
    {
        public long Low, High;
        public void Add(long shift)
        {
            if (shift < 0) Low += shift;
            else High += shift;
        }
    }

    public (Verdict Verdict, Room After) Merge(ReadOnlySpan<Attempt> edits, Proof proof = Proof.Exact)
    {
        long red = Red, blue = Blue;
        bool anonymous = false;
        foreach (var e in edits)
        {
            if (e.Origin != this || e.Reply.Code == Code.Unset) return (Verdict.DifferentBase, this);
            anonymous |= e.Reply.Code == Code.No;
            if (e.Reply.Applied) { red += e.Red; blue += e.Blue; }
        }

        var margins = proof == Proof.PairSums && anonymous ? Cuts : Rules;
        Span<Extrema> totals = stackalloc Extrema[margins.Length];
        totals.Clear();
        foreach (var e in edits)
            if (e.Reply.Applied)
                for (int i = 0; i < margins.Length; i++)
                    totals[i].Add(margins[i].Shift(e));

        bool unknown = false;
        foreach (var e in edits)
        {
            bool hidden = e.Reply.Code == Code.No;
            int count = hidden ? margins.Length : Rules.Length;
            for (int i = 0; i < count; i++)
            {
                var m = margins[i];
                long own = m.Shift(e);
                long value = m.At(Red, Blue) + own;
                var other = totals[i];
                // A request cannot come before itself.
                if (e.Reply.Applied)
                {
                    if (own < 0) other.Low -= own;
                    else other.High -= own;
                }

                if (hidden)
                {
                    // Even a sum of two margins remaining negative proves denial.
                    if (value + other.High < 0) break;
                    if (i + 1 == count) unknown = true;
                }
                else if (e.Reply.Code == m.Failure)
                {
                    if (value + other.High >= 0) return (Verdict.Conflict, this);
                    break; // Later failures were not observable.
                }
                else if (value + other.Low < 0 ||
                    (e.Reply.Remaining.HasValue && m == Free && (other.Low != 0 || other.High != 0)))
                    return (Verdict.Conflict, this);
            }
        }

        if (unknown)
        {
            if (proof != Proof.Exact) return (Verdict.Unknown, this);
            if (CanBecomeYes(edits)) return (Verdict.Conflict, this);
        }
        return (Verdict.Safe, new Room(checked((int)red), checked((int)blue)));
    }

    // Only after every accepted edit passed the tests above: each subset fits
    // in the room. Thus shifting a bit never wraps into another row. OR gives
    // all choices of taking or skipping an edit, collapsing equal states.
    private bool CanBecomeYes(ReadOnlySpan<Attempt> edits)
    {
        const int width = Capacity + 1;
        if (width * width > 128) throw new NotSupportedException();
        UInt128 reachable = UInt128.One << (Red * width + Blue);
        foreach (var e in edits)
            if (e.Reply.Applied)
            {
                int step = e.Red * width + e.Blue;
                reachable |= step < 0 ? reachable >> -step : reachable << step;
            }

        foreach (var e in edits)
            if (e.Reply.Code == Code.No)
                for (var bits = reachable; bits != 0; bits &= bits - 1)
                {
                    int index = (int)UInt128.TrailingZeroCount(bits);
                    if (Decide(index / width + (long)e.Red, index % width + (long)e.Blue, e.Show).Applied)
                        return true;
                }
        return false;
    }
}
