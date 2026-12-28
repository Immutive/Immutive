using System.Numerics;
using F = Patch.Field;

// A patch panel. Each of its two junctions must have even parity.
internal readonly partial record struct Patch
{
    [Explore]
    public static bool Allows(bool A, bool B, bool Link, bool C, bool D) =>
        (A ^ B) == Link && (C ^ D) == Link;
}

// Zero is an invalid draft. Zero *offset* is a valid choice.
internal readonly partial record struct Route
{
    [Explore]
    public static bool Allows(bool Local, bool Remote) => Local != Remote;
}

#if NEGATIVE
internal readonly partial record struct Shadow
{
    public bool Left { get => false; init { } }
    [Explore]
    public static bool Allows(bool Left, bool Right) => Left && !Right;
}
#endif

static class Moves
{
    // Keep a stable disassembly target. Inputs are already verified and not constants.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static Patch.Verified ApplyOnce(Patch.Verified origin, Patch.Move move) => origin.Apply(move);

    internal static void Run()
    {
        var origin = default(Route.Verified);
        var swap = Route.Move.Find(Route.Field.Remote)!.Value;
        var away = origin.Apply(swap);
        if (default(Route).Valid || Route.Verified.TryCreate(default) != null ||
            origin.Value != new Route(Local: true) || away.Value != new Route(Remote: true) ||
            away.Apply(swap) != origin || Route.Verified.TryCreate(away.Value) != away)
            throw new Exception("Zero-initialized verified value or round-trip failed");
        Console.WriteLine($"Route: default draft valid? {default(Route).Valid}. Verified: {origin.Value.Enabled} -> {away.Value.Enabled}");

        var both = Stereo.Move.Find(Stereo.Field.Left)!.Value;
        if (default(Stereo.Verified).Apply(both).Value != new Stereo(true, true) || both.Then(both).Flips != 0 ||
            Mixer.Move.Find(Mixer.Field.Left) != null)
            throw new Exception("Wrong universal flip");

        var link = Patch.Move.Find(F.Link)!.Value;
        var reroute = Patch.Move.Find(F.A, keep: F.Link)!.Value;
        var combined = link.Then(reroute);
#if NEGATIVE
        _ = origin.Apply(combined);
#endif
        Console.WriteLine($"Flip Link via [{link.Flips}]. Then [{reroute.Flips}] = [{combined.Flips}].");

        // Reference: try every possible operation against every possible state.
        int all = (int)F.All;
        bool Preserves(int delta) => Enumerable.Range(0, all + 1).All(x =>
            Patch.From((F)x).Valid == Patch.From((F)(x ^ delta)).Valid);
        int[] moves = Enumerable.Range(0, all + 1).Where(Preserves).ToArray();
        for (int must = 0; must <= all; must++)
        for (int keep = 0; keep <= all; keep++)
        {
            var m = Patch.Move.Find((F)must, (F)keep);
            int size = moves.Where(x => (x & must) == must && (x & keep) == 0)
                            .Select(x => BitOperations.PopCount((uint)x)).DefaultIfEmpty(-1).Min();
            if (m is null ? size != -1 :
                BitOperations.PopCount((uint)m.Value.Flips) != size ||
                (m.Value.Flips & (F)must) != (F)must || (m.Value.Flips & (F)keep) != 0 ||
                !moves.Contains((int)m.Value.Flips))
                throw new Exception($"Wrong operation for {must}, keep {keep}");
        }
        for (int x = 0; x <= all; x++)
        {
            var p = Patch.From((F)x);
            var checkedValue = Patch.Verified.TryCreate(p);
            if (checkedValue.HasValue != p.Valid) throw new Exception("Invalid construction");
            if (checkedValue is { } v && (v.Value != p || ApplyOnce(v, combined) != v.Apply(link).Apply(reroute) ||
                !v.Apply(combined).Value.Valid || v.Apply(default) != v))
                throw new Exception("Composition failed");
        }
        Console.WriteLine($"Patch: {moves.Length} symmetries. All 1,024 requests agree.");
    }
}
