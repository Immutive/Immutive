using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text.Json;

internal static class ContractTests
{
    private enum Reply { No, Yes }
    private enum ByteReply : byte { No }
    private readonly record struct Counter(int Count, bool Ready, Reply Last);
    private readonly record struct Computed(int Number)
    {
        public int Value => throw new InvalidOperationException("Must reject before reading a getter.");
    }

    public static void Run()
    {
        var start = new Counter(int.MaxValue, true, Reply.No);
        var next = new Counter(int.MinValue, false, Reply.Yes);
        var model = JsonSerializer.SerializeToElement(Contract.Define<Counter, int, Reply, bool>(
            "wrap", start, [next, start], [0, 1], [Reply.Yes, Reply.No], [false, true],
            (s, q) => s.Ready && q > 0,
            (s, q, n, y, e) => n.Count == unchecked(s.Count + q) && !n.Ready && n.Last == y
                && y == (s.Last == Reply.No ? Reply.Yes : Reply.No) && e));
        Check(model.GetProperty("initial").GetInt32() == 1);
        Check(model.GetProperty("domains")[0][0].GetProperty("fields").GetProperty("Last").GetInt32() == 1);
        Check(!model.GetProperty("domains")[3][0].GetProperty("fields").GetProperty("").GetBoolean());
        Check(JsonElement.DeepEquals(model.GetProperty("pre"),
            JsonElement.Parse("""["&&",["field",0,"Ready"],[">",["field",1,""],0]]""")));
        Check(model.GetProperty("enabled").GetRawText() == "[[1,1]]");
        Check(model.GetProperty("edges").GetRawText() == "[[1,1,0,0,1]]");
        Check(JsonElement.DeepEquals(model.GetProperty("post")[1][2],
            JsonElement.Parse("""["==",["field",3,""],["?:",["==",["field",0,"Last"],0],1,0]]""")));

        int captured = 0;
        Reject(() => Probe(0, [0], (s, q) => s == captured));
        Reject(() => Probe(0, [0], (s, q) => s == Environment.TickCount));
        Reject(() => Probe(0, [0], (s, q) => Math.Abs(s) > q));
        Reject(() => Contract.Define<int, int, bool, bool>("post", 0, [0], [0], [true], [false],
            (s, q) => false, (s, q, n, y, e) => n == captured));
        Reject(() => Probe(0, [0], (s, q) => (long)s > q));
        Reject(() => Probe(0, [0], (s, q) => checked(s + q) > 0));
        Reject(() => Probe(0, [0], (s, q) => ~s > q));
        Reject(() => Probe(0, [0], (s, q) => s * q > 0));
        Reject(() => Probe(0, [], (s, q) => true));
        Reject(() => Probe(0, [1], (s, q) => true));
        Reject(() => Probe(0, [0, 0], (s, q) => true));
        Reject(() => Probe(start, [start, start], (s, q) => true));
        Reject(() => Probe(ByteReply.No, [ByteReply.No], (s, q) => true));
        Reject(() => Probe(new Computed(1), [new(1)], (s, q) => s.Value > 0));
    }

    private static object Probe<S>(S initial, S[] states, Expression<Func<S, int, bool>> pre)
        where S : struct => Contract.Define<S, int, bool, bool>("probe", initial, states,
            [1], [true], [false], pre, (s, q, n, y, e) => true);

    private static void Reject(Action action, [CallerArgumentExpression(nameof(action))] string? source = null)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException($"Accepted an unsupported contract: {source}");
    }

    private static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? source = null)
    {
        if (!ok) throw new InvalidOperationException($"Unexpected finite contract encoding: {source}");
    }
}
