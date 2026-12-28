[AttributeUsage(AttributeTargets.Method)]
internal sealed class ExploreAttribute : Attribute;

// An immutable draft can be invalid. Only the predicate is authoritative.
internal readonly partial record struct Show
{
    [Explore]
    public static bool Allows(bool Live, bool Studio, bool Remote, bool Rehearsal, bool Archive, bool Consent) =>
        (!Live || ((Studio || Remote) && !Rehearsal)) &&
        !(Studio && Remote) && (!Archive || Consent);
}

internal readonly partial record struct Mixer
{
    [Explore]
    public static bool Allows(bool Left, bool Right) => !(Left && Right);
}

internal readonly partial record struct Stereo
{
    [Explore]
    public static bool Allows(bool Left, bool Right) => Left == Right;
}

#if NEGATIVE
internal readonly partial record struct Never
{
    [Explore]
    public static bool Allows(bool Live) => Live && !Live;
}

internal readonly partial record struct Clock
{
    [Explore]
    public static bool Allows(bool Live) => Live || DateTime.Now.Hour == 9;
}
#endif

internal static class Program
{
    static void Main()
    {
        var draft = new Show(Live: true, Rehearsal: true);
        var fix = draft.Repair(keep: Show.Field.Live)!.Value;
        Console.WriteLine($"Repair: {fix.Count} closest, must change {fix.MustChange}, example {fix.Example}");
        if (fix.Count != 2 || fix.MustChange != Show.Field.Rehearsal ||
            fix.MayChange != (Show.Field.Studio | Show.Field.Remote | Show.Field.Rehearsal) ||
            !fix.Example.Valid || draft.Repair(Show.Field.Live | Show.Field.Rehearsal) != null)
            throw new Exception("Ambiguity or pinned contradiction lost");

        var start = new Mixer();
        var fault = start.NearestFailure()!.Value;
        var area = start.Freedom()!.Value;
        Console.WriteLine($"First failure: {fault.Example}. Free together: {area.Free} ({area.Count} optima).");
        if (fault.MustChange != Mixer.Field.All || area.Count != 2 || area.Common != 0 ||
            area.Union != Mixer.Field.All || area.Free == area.Union)
            throw new Exception("Individually safe does not imply jointly safe");

        var idle = new Show(Rehearsal: true); // valid, but switching Live on would fail
        var ready = idle.Prepare(free: Show.Field.Live)!.Value;
        Console.WriteLine($"Prepare Live: {ready.Count} ways. Example: {ready.Example}");
        if (ready.Count != 2 || ready.MustChange != Show.Field.Rehearsal ||
            !ready.Example.Valid || !(ready.Example with { Live = true }).Valid)
            throw new Exception("Unsafe preparation");

        // Each future input can be accommodated. No single context handles both.
        if (new Stereo().Prepare(Stereo.Field.Left) != null ||
            new Stereo(Left: true).Repair(keep: Stereo.Field.Left)?.Example != new Stereo(true, true))
            throw new Exception("Mixed up 'for all, exists' and 'exists, for all'");
#if NEGATIVE
        _ = idle.Prepare(Mixer.Field.Left);
#endif
        try { _ = new Mixer().Prepare((Mixer.Field)4); throw new Exception("Unknown field accepted"); }
        catch (ArgumentOutOfRangeException) { }
        try { _ = idle.Prepare(Show.Field.Live, Show.Field.Live); throw new Exception("Pinned free field"); }
        catch (ArgumentException) { }
        Checks.Run();
        Moves.Run();
        Scale.Run();
    }
}
