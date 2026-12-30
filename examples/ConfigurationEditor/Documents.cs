using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.StateMachines;
using Immutive.ValueCollections;

namespace ConfigurationEditor;

// The wire format is independent of the editor and the in-memory collection type.
internal static partial class Documents
{
    public const int Limit = 32 * 1024;
    private sealed record Legacy(int Version, int Capacity, ImmutableArray<QueueRule> Queues);
    private sealed record FileData<T>(int Version, Limits Pool, T Queues);
    private const int Depth = 8;

    // Preserve both input formats and snapshot export when trimming the browser build.
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = Depth)]
    [JsonSerializable(typeof(Legacy))]
    [JsonSerializable(typeof(FileData<ImmutableArray<QueueRule>>), TypeInfoPropertyName = "DraftFile")]
    [JsonSerializable(typeof(FileData<ValueArray<QueueRule>>), TypeInfoPropertyName = "SnapshotFile")]
    private sealed partial class Wire : JsonSerializerContext;

    public static byte[] Export(Settings value) =>
        JsonSerializer.SerializeToUtf8Bytes(new FileData<ValueArray<QueueRule>>(
            2, new(value.Pool.Minimum, value.Pool.Capacity), value.Queues), Wire.Default.SnapshotFile);

    internal static byte[] Serialize(Limits pool, ImmutableArray<QueueRule> queues) =>
        JsonSerializer.SerializeToUtf8Bytes(new FileData<ImmutableArray<QueueRule>>(2, pool, queues), Wire.Default.DraftFile);

    public static Settings? Import(ReadOnlyMemory<byte> bytes) => Import(bytes, out _);

    public static Settings? Import(ReadOnlyMemory<byte> bytes, out IReadOnlyList<SettingsIssue> issues)
    {
        issues = [];
        if (bytes.Length > Limit) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new() { MaxDepth = Depth });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) ||
                v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var version)) return null;
            var candidate = version switch
            {
                1 when root.Deserialize(Wire.Default.Legacy) is { } old => new Draft(new(1, old.Capacity), old.Queues),
                2 when root.Deserialize(Wire.Default.DraftFile) is { } file => new Draft(file.Pool, file.Queues),
                _ => null
            };
            if (candidate is null) return null;
            var result = Settings.Evaluate(candidate);
            issues = result.Issues;
            return result.Value;
        }
        catch (JsonException) { return null; }
    }
}

// History belongs to a single editor. Import, restore and commit share one publication path.
internal sealed class Revisions
{
    private History<Settings> history = new(Settings.Accept(new(new(2, 10),
        [new(1, "Exports", 5), new(2, "Notifications", 3)]))!, capacity: 20);

    // A → B → A can recover the very same object while a file is being read.
    public long Revision => history.Revision;
    public Settings Current => history.Current;
    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;
    public int PlanRuns { get; private set; } = 1;
    public int[] DispatchOrder { get; private set; }

    public Revisions() => DispatchOrder = Plan(Current);

    // Weighted round robin uses queue order, IDs and weights, never the pool minimum.
    private static int[] Plan(Settings value) =>
        [.. value.Queues.SelectMany(q => Enumerable.Repeat(q.Id, q.Slots))];

    public bool Apply(Settings value) => value != Current && Publish(history.Record(value));
    public bool Move(int delta) => Publish(history.Move(delta));

    private bool Publish(History<Settings>? next)
    {
        if (next is null) return false;
        static IEnumerable<(int Id, int Slots)> Weights(Settings value) => value.Queues.Select(q => (q.Id, q.Slots));
        if (!Weights(Current).SequenceEqual(Weights(next.Current)))
        {
            DispatchOrder = Plan(next.Current);
            PlanRuns++;
        }
        history = next;
        return true;
    }
}
