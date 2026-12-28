using System.Numerics;
using Field = Selection.Field;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ExploreAttribute : Attribute;

// The three extension requests are variables. Counterexamples learned from
// the current timeline and observations become pinned inputs to the solver.
// Each is a minimal forbidden set, not an independently editable switch.
internal readonly partial record struct Selection
{
    [Explore]
    public static bool Allows(bool Opening, bool Talk, bool Song,
        bool NoO, bool NoT, bool NoS, bool NoOT, bool NoOS, bool NoTS, bool NoOTS) =>
        !(Opening && NoO) && !(Talk && NoT) && !(Song && NoS) &&
        !(Opening && Talk && NoOT) && !(Opening && Song && NoOS) &&
        !(Talk && Song && NoTS) && !(Opening && Talk && Song && NoOTS);
}

[Flags]
internal enum Extra { None = 0, Opening = 1, Talk = 2, Song = 4, All = 7 }

[Flags]
internal enum Problem { None = 0, Cue = 1, End = 2, Promise = 4 }

// Three editors independently ask to add a minute to different parts of a
// 2 + 3 + 3 minute show. Only the singer may also observe an exact start.
internal sealed class Rundown
{
    public int End { get; }
    public int Cue { get; }
    public bool Announce { get; }
    private const int IntroMinutes = 2, TalkMinutes = 3, SongMinutes = 3;
    private readonly History original;
    private readonly Selection constraints;
    private const Field Controls = Field.Opening | Field.Talk | Field.Song;
    private const Field Facts = Field.All & ~Controls;

    public Rundown(int end, int cue, bool announce)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(end, IntroMinutes + TalkMinutes + SongMinutes);
        ArgumentOutOfRangeException.ThrowIfLessThan(cue, IntroMinutes + TalkMinutes);
        (End, Cue, Announce) = (end, cue, announce);
        original = History.Create(0, [new(IntroMinutes, 0, end),
            new(TalkMinutes, 0, cue), new(SongMinutes, 0, end)], blockSize: 1);

        // A bad subset is itself a possible prefix. Store only minimal witnesses.
        bool Block(Extra set)
        {
            if (Explain(set) == 0) return false;
            for (int bits = (int)set; bits != 0; bits &= bits - 1)
                if (Explain(set ^ (Extra)(bits & -bits)) != 0) return false;
            return true;
        }
        const Extra o = Extra.Opening, t = Extra.Talk, s = Extra.Song;
        constraints = new(false, false, false, Block(o), Block(t), Block(s),
            Block(o | t), Block(o | s), Block(t | s), Block(o | t | s));
    }

    internal static int Minutes(Extra mask, Extra part) =>
        (part switch
        {
            Extra.Opening => IntroMinutes, Extra.Talk => TalkMinutes, Extra.Song => SongMinutes,
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        }) + ((mask & part) == 0 ? 0 : 1);

    public Problem Explain(Extra mask)
    {
        if ((mask & ~Extra.All) != 0) throw new ArgumentOutOfRangeException(nameof(mask));
        // Every possible predecessor subset shifts the singer's observed cue.
        // For positive edits, latest cue and latest end occur with all edits.
        Extrema beforeSong = default;
        foreach (Extra part in (ReadOnlySpan<Extra>)[Extra.Opening, Extra.Talk])
            if ((mask & part) != 0) beforeSong.Add(1);
        Problem reason = 0;
        if (Announce && (mask & Extra.Song) != 0 && !beforeSong.Unchanged) reason |= Problem.Promise;
        if (original.Final - SongMinutes + beforeSong.High > Cue) reason |= Problem.Cue;
        if (beforeSong.High + Minutes(mask, Extra.Song) > original.AllowedAt(2).Max) reason |= Problem.End;
        return reason;
    }

    public Selection Draft(Extra mask)
    {
        if ((mask & ~Extra.All) != 0) throw new ArgumentOutOfRangeException(nameof(mask));
        return Selection.From(constraints.Enabled | (Field)mask);
    }

    public static Extra Edits(Selection s) => (Extra)(s.Enabled & Controls);

    // First ask for a nearest repair. Split on ambiguous fields only to recover
    // all tied alternatives. Neither new requests nor changes of policy are allowed.
    public IEnumerable<Extra> Options(Extra wanted, Extra pinned = Extra.None)
    {
        if ((pinned & ~wanted) != 0) throw new ArgumentException("Only requested extensions can be pinned");
        var start = Draft(wanted);
        Field keep = Facts | (Field)pinned | (Controls & ~(Field)wanted);
        if (start.Repair(keep) is not { } best) yield break;
        foreach (var pick in Split(start, keep, BitOperations.PopCount((uint)Edits(best.Example))))
            yield return pick;

        static IEnumerable<Extra> Split(Selection current, Field keep, int target)
        {
            if (current.Repair(keep) is not { } best ||
                BitOperations.PopCount((uint)Edits(best.Example)) != target) yield break;
            if (best.Count == 1) { yield return Edits(best.Example); yield break; }
            ulong ties = (ulong)(best.MayChange & ~best.MustChange);
            Field bit = (Field)(1UL << BitOperations.TrailingZeroCount(ties));
            foreach (var option in Split(current, keep | bit, target)) yield return option;
            foreach (var option in Split(Selection.From(current.Enabled ^ bit), keep | bit, target)) yield return option;
        }
    }

    // Largest set of independent permissions after fixing the pinned requests.
    public Selection.Envelope? Permit(Extra wanted, Extra pinned)
    {
        if ((wanted & ~Extra.All) != 0) throw new ArgumentOutOfRangeException(nameof(wanted));
        if ((pinned & ~wanted) != 0) throw new ArgumentException("Pins outside request");
        return Draft(pinned).Freedom(Facts | (Field)pinned | (Controls & ~(Field)wanted));
    }

    internal History? Apply(Extra mask, out Violation? failure)
    {
        if ((mask & ~Extra.All) != 0) throw new ArgumentOutOfRangeException(nameof(mask));
        History current = original;
        failure = null;
        for (int i = 0; i < 3; i++)
        {
            var part = (Extra)(1 << i);
            if ((part & mask) == 0) continue;
            var next = current.Change(i, Minutes(mask, part), out failure);
            if (next == null) return null;
            current = next;
        }
        return current;
    }
}

// A ticket is created only after both the all-orders test and actual replay.
// Readiness belongs to the immutable ticket, not the current screen.
internal sealed class Ticket
{
    private readonly Selection.Verified verified;
    public Extra Parts => Rundown.Edits(verified.Value);
    public History Timeline { get; }
    internal Rundown Rules { get; }
    public int Opening => Rundown.Minutes(Parts, Extra.Opening);
    public int Song => Rundown.Minutes(Parts, Extra.Song);
    public int Start => Timeline.Final - Song;

    private Ticket(Rundown rules, Selection.Verified selected, History timeline) =>
        (Rules, verified, Timeline) = (rules, selected, timeline);
    public static Ticket? TryCreate(Rundown rules, Extra parts) =>
        Selection.Verified.TryCreate(rules.Draft(parts)) is { } v &&
        rules.Apply(parts, out _) is { } timeline ? new Ticket(rules, v, timeline) : null;

    // Sound checks the singer's position and length. Picture checks the cut
    // after the opening. A check is portable exactly when its observation agrees.
    public (int, int) SoundCue => (Start, Song);
    public int PictureCut => Opening;
}
