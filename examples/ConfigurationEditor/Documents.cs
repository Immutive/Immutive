using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConfigurationEditor;

// The wire format is independent of the editor and the in-memory collection type.
internal static class Documents
{
    public const int Limit = 32 * 1024;
    private sealed record Legacy(int Version, int Capacity, ImmutableArray<QueueRule> Queues);
    private sealed record FileData<T>(int Version, Limits Pool, T Queues);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    public static byte[] Export(Settings value) =>
        Serialize(new(value.Pool.Minimum, value.Pool.Capacity), value.Queues);

    internal static byte[] Serialize<T>(Limits pool, T queues) =>
        JsonSerializer.SerializeToUtf8Bytes(new FileData<T>(2, pool, queues), Options);

    public static Settings? Import(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > Limit) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new() { MaxDepth = Options.MaxDepth });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) ||
                v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var version)) return null;
            var candidate = version switch
            {
                1 when root.Deserialize<Legacy>(Options) is { } old => new Draft(new(1, old.Capacity), old.Queues),
                2 when root.Deserialize<FileData<ImmutableArray<QueueRule>>>(Options) is { } file => new Draft(file.Pool, file.Queues),
                _ => null
            };
            return Settings.Accept(candidate);
        }
        catch (JsonException) { return null; }
    }
}

// History belongs to a single circuit. Import, restore and commit share one publication path.
internal sealed class Revisions
{
    private readonly List<Settings> entries = [Settings.Accept(new(new(2, 10),
        [new(1, "Exports", 5), new(2, "Notifications", 3)]))!];
    private int index;
    // A → B → A can recover the very same object while a file is being read.
    public long Revision { get; private set; }
    public Settings Current => entries[index];
    public bool CanUndo => index > 0;
    public bool CanRedo => index + 1 < entries.Count;
    public int PlanRuns { get; private set; } = 1;
    public int[] DispatchOrder { get; private set; }

    public Revisions() => DispatchOrder = Plan(Current);

    // Weighted round robin uses queue order, IDs and weights, never the pool minimum.
    private static int[] Plan(Settings value) =>
        [.. value.Queues.SelectMany(q => Enumerable.Repeat(q.Id, q.Slots))];

    public bool Apply(Settings value)
    {
        if (value == Current) return false;
        entries.RemoveRange(index + 1, entries.Count - index - 1);
        entries.Add(value);
        Move(1);
        if (entries.Count > 21) { entries.RemoveAt(0); index--; }
        return true;
    }

    public void Move(int delta)
    {
        if (delta != 1 && delta != -1 || (uint)(index + delta) >= entries.Count) return;
        var before = Current;
        index += delta;
        Revision++;
        if (!before.Queues.Select(q => (q.Id, q.Slots)).SequenceEqual(Current.Queues.Select(q => (q.Id, q.Slots))))
        {
            DispatchOrder = Plan(Current);
            PlanRuns++;
        }
    }
}
