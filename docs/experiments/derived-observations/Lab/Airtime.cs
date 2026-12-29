// #303. Confirmation concerns a visible promise. The application defines the
// publication boundary: atomic edits publish one result, separate edits publish two.
internal static class Airtime
{
    private readonly record struct Show(int Opening, int Talk, int Song)
    {
        public int End => Opening + Talk + Song;
    }

    public static void Run()
    {
        int sequences = 0, asksFinal = 0, asksContinuous = 0, expired = 0;
        var original = new Show(3, 4, 3);
        var initial = Receipt<int>.Confirm(original.End, at: 0, expiresAt: 3);
        foreach (int talk in new[] { 3, 4, 5 })
        foreach (int song in new[] { 2, 3, 4 })
        foreach (bool atomic in new[] { false, true })
        {
            var first = original with { Talk = talk };
            var last = first with { Song = song };
            int[] replay = atomic ? [last.End] : [first.End, last.End];
            var branch = (atomic ? initial : initial.Observe(first.End, 1)).Observe(last.End, 2);
            foreach (int t in new[] { 2, 3, 4 })
            {
                bool final = branch.CanReuse(t);
                bool continuous = branch.CanReuse(t, everyStep: true);
                Checks.Require(final == (t < 3 && replay[^1] == original.End));
                Checks.Require(continuous == (t < 3 && replay.All(x => x == original.End)));
                if (t < 3)
                {
                    if (!final) asksFinal++;
                    if (!continuous) asksContinuous++;
                }
                else if (!final && !continuous) expired++;
                sequences++;
            }
        }
        var extended = initial.Observe(11, 1).Observe(10, 2);
        var missing = initial.Observe(10, 2, complete: false);
        Checks.Require(extended.CanReuse(2) && !extended.CanReuse(2, true) &&
            !extended.CanReuse(3) && missing.CanReuse(2) && !missing.CanReuse(2, true));
        Console.WriteLine($"Airtime 10 → 11 → 10. {sequences} checks. Before expiry, prompts / 18 final={asksFinal}, " +
            $"every-step={asksContinuous}. At/after expiry both require review in {expired}/36.");
    }
}
