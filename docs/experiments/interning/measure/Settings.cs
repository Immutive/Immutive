using System.Collections.Concurrent;

namespace Interning;

// Only this sealed synthetic model gives V exactly the same meaning as S for Podaga.
// The text is a pure function of the two inputs. There is no arbitrary string constructor.
internal sealed class Option : IInternable<Option>, Podaga.Interning.IInternable<Option>
{
    public int Id { get; }
    public string Payload { get; }
    private readonly uint code;

    internal Option(int id, int length)
    {
        Id = id;
        Payload = length == 0 ? "" : new string((char)('A' + id % 26), length);
        code = Code(id, length);
    }

    private static uint Code(int id, int length) => length == 1 ? 0 : unchecked((uint)(id * 16777619 + length)); // 1 selects the collision probe
    public uint? InternCode => code;
    public override int GetHashCode() => unchecked((int)code);
    public bool Equals(Option? x) => x != null && Id == x.Id && Payload.Length == x.Payload.Length;
    public override bool Equals(object? obj) => Equals(obj as Option);
    public Option Intern(Podaga.Interning.IInternator pool) => pool.Intern(this);

    internal readonly struct Key(int id, int length, Option? raw = null) : IKey<Option>
    {
        public int Hash => (int)Code(id, length);
        public bool Matches(Option v) => v.Id == id && v.Payload.Length == length;
        public Option Build() => raw ?? new(id, length);
    }
    public static Option Normalize(InterningContext c, Option raw) =>
        c.GetOrAdd<Option, Key>(new(raw.Id, raw.Payload.Length, raw));
    public static Option Create(InterningContext c, int id, int length) =>
        c.GetOrAdd<Option, Key>(new(id, length));
    public static Option Create(int id, int length) =>
        Create(InterningContext.DefaultWeak, id, length);
}

internal sealed class OptionComparer : IEqualityComparer<Option>, IAlternateEqualityComparer<Option.Key, Option>
{
    public bool Equals(Option? x, Option? y) => ReferenceEquals(x, y) ||
        x != null && y != null && x.Id == y.Id && x.Payload.Length == y.Payload.Length;
    public int GetHashCode(Option item) => new Option.Key(item.Id, item.Payload.Length).Hash;
    public int GetHashCode(Option.Key key) => key.Hash;
    public bool Equals(Option.Key key, Option item) => key.Matches(item);
    public Option Create(Option.Key key) => key.Build();
}

internal static class Settings
{
    internal static Job Make(string method, int length)
    {
        switch (method)
        {
            case "raw": return new(id => new Option(id, length));
            case "bare":
            case "lock":
            case "alternate":
                var set = new HashSet<Option>(new OptionComparer());
                var alternate = set.GetAlternateLookup<Option.Key>();
                Option Get(Option x)
                {
                    if (set.TryGetValue(x, out var found)) return found;
                    set.Add(x);
                    return x;
                }
                if (method == "bare") return new(id => Get(new(id, length)));
                if (method == "lock") return new(id =>
                {
                    var x = new Option(id, length);
                    lock (set) return Get(x);
                });
                return new(id =>
                {
                    var key = new Option.Key(id, length);
                    lock (set) if (alternate.TryGetValue(key, out var found)) return found;
                    var x = key.Build();
                    lock (set) return Get(x);
                });
            case "concurrent":
                var dict = new ConcurrentDictionary<Option, Option>(new OptionComparer());
                return new(id =>
                {
                    var x = new Option(id, length);
                    return dict.GetOrAdd(x, x);
                });
            case "typed":
                var map = new Dictionary<(int, int), Option>();
                return new(id =>
                {
                    lock (map)
                    {
                        if (map.TryGetValue((id, length), out var hit)) return hit;
                        return map[(id,length)] = new Option(id, length);
                    }
                });
            case "podaga":
                var external = new Podaga.Interning.WeakHash();
                return new(id => new Option(id, length).Intern(external), external);
            case "implicit": return new(id => Option.Create(id, length));
            case "weak":
            case "weak-post":
            case "strong":
            case "strong-post":
                var context = method.StartsWith("strong", StringComparison.Ordinal)
                    ? InterningContext.CreateStrong() : InterningContext.CreateWeak();
                return method.EndsWith("-post", StringComparison.Ordinal)
                    ? new(id => context.Intern(new Option(id, length)))
                    : new(id => Option.Create(context, id, length));
            default: throw new ArgumentException(method);
        }
    }
}
