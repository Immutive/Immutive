using Interning;
namespace Demo;

[Internable]
public sealed partial record Tag(string Name, int Rank)
{
    [InterningFactory]
    public static Tag Create(string name, int rank) => new(name.Trim(), rank);
}

[Internable]
public sealed partial record Stamp(int Code)
{
    [InterningFactory]
    public static partial Stamp Create(int code);
}

[Interned]
public sealed partial class Theme
{
    public string Name { get; }
    public int Rank { get; }
}

[Interned]
public sealed partial class Layout
{
    public Theme Theme { get; }
    public int Width { get; }
}
