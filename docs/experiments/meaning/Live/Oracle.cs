using System.Numerics;

internal static class Oracle
{
    private const int Opening = 1, Talk = 2, Song = 4;

    private readonly record struct Show(int OpeningMinutes, int TalkMinutes, int SongMinutes)
    {
        public Show Extend(int part) => part switch
        {
            Opening => this with { OpeningMinutes = OpeningMinutes + 1 },
            Talk => this with { TalkMinutes = TalkMinutes + 1 },
            Song => this with { SongMinutes = SongMinutes + 1 },
            _ => throw new System.ArgumentOutOfRangeException(nameof(part))
        };
    }

    public static bool Safe(int end, int cue, bool promise, int mask)
    {
        var original = new Show(2, 3, 3);
        return Replay(original, mask);

        (bool Ok, int? Start) Reply(Show proposal, int part)
        {
            int start = proposal.OpeningMinutes + proposal.TalkMinutes;
            bool ok = start <= cue && start + proposal.SongMinutes <= end;
            return (ok, ok && promise && part == Song ? start : null);
        }

        // Try each remaining request as the next edit, in every possible order.
        bool Replay(Show current, int remaining)
        {
            for (int part = Opening; part <= Song; part <<= 1)
            {
                if ((remaining & part) == 0) continue;
                var alone = Reply(original.Extend(part), part);
                var next = current.Extend(part);
                if (!alone.Ok || Reply(next, part) != alone || !Replay(next, remaining ^ part))
                    return false;
            }
            return true;
        }
    }

    public static int Best(int end, int cue, bool promise, int requested, int pinned)
    {
        int bestSize = -1, answers = 0;
        for (int mask = 0; mask <= (Opening | Talk | Song); mask++)
        {
            if ((mask & ~requested) != 0 || (mask & pinned) != pinned) continue;
            if (!Safe(end, cue, promise, mask)) continue;
            int size = BitOperations.PopCount((uint)mask);
            if (size > bestSize) { bestSize = size; answers = 0; }
            if (size == bestSize) answers |= 1 << mask;
        }
        return answers;
    }
}
