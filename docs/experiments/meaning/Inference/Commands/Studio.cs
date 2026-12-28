internal readonly record struct State(int Opening, int Talk, int Song, int Gain, int Light);

[Commands]
internal static partial class Studio
{
    static bool Allows(State s) =>
        s.Opening > 0 && s.Talk > 0 && s.Song > 0 &&
        (long)s.Opening + s.Talk + s.Song <= 10;

    static Edit Intro => new(s => s with { Opening = s.Opening + 1 });
    static Edit Talk => new(s => s with { Talk = s.Talk + 1 });
    static Edit Song => new(s => s with { Song = s.Song + 1 });
    static Edit Promise => new(s => s with { Song = s.Song + 1 }, t => t.Opening + t.Talk);
    static Edit Brighten => new(s => s with { Light = s.Light + 1 });
    static Edit Louder => new(s => s with { Gain = s.Gain + 1 });
    static Edit Mute => new(s => s with { Gain = 0 });
    static Edit Report => new(s => s with { Light = s.Light + 1 }, t => t.Gain);
    static Edit Follow => new(s => s with { Light = s.Gain });
    static Edit Swap => new(s => s with { Light = s.Gain, Gain = s.Light });
}

#if NEGATIVE
[Commands]
internal static partial class Impure
{
    static bool Allows(State s) => true;
    static Edit Clock => new(s => s with { Gain = Environment.TickCount });
}

[Commands]
internal static partial class ImpureReply
{
    static bool Allows(State s) => true;
    static Edit Observe => new(s => s with { Gain = 1 }, t => Environment.TickCount);
}

[Commands]
internal static partial class MayThrow
{
    static bool Allows(State s) => true;
    static Edit Over => new(s => s with { Gain = checked(s.Gain + 1) });
}
#endif
