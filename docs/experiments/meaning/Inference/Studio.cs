internal readonly record struct Show(int Opening, int Talk, int Song, bool Remote, int Delay, int Limit);

[Derive]
internal static partial class Studio
{
    public static int Start(Show s) => s.Opening + s.Talk;
    public static int Picture(Show s) => s.Opening;
    public static (int Start, int Duration) Sound(Show s) => (Start(s), s.Song);
    public static int End(Show s) => Start(s) + s.Song;
    public static int Monitor(Show s) => Start(s) * 60 + (s.Remote ? s.Delay : 0);
    public static bool Fits(Show s) => End(s) <= s.Limit;
}
