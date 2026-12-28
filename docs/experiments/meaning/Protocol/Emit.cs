using System.Text;
using Microsoft.CodeAnalysis.CSharp;

record Op(string Name, params string[] After);
enum Layout { Explicit, Factored, Chains }

// Every operation occurs once. Each prefix denotes a downward-closed set of
// completed operations. Two orders reaching the same set have the same future.
static class Emit
{
    public static (string Source, int Methods) Api(Op[] ops, Layout layout, string? payload = null)
    {
        if (ops.Length is < 1 or > 30) throw new ArgumentOutOfRangeException(nameof(ops));
        var ids = Enumerable.Range(0, ops.Length).ToArray();
        var names = ids.ToDictionary(i => ops[i].Name);
        if (names.Keys.Any(n => !SyntaxFacts.IsValidIdentifier(n) ||
            SyntaxFacts.GetKeywordKind(n) != SyntaxKind.None || n is "Start" or "Finish"))
            throw new ArgumentException("Use distinct C# operation names");
        int Bit(int i) => 1 << i;
        int all = Bit(ops.Length) - 1;
        var needs = ops.Select(op => op.After.Aggregate(0, (m, s) => m | Bit(names[s]))).ToArray();
        bool Ready(int done, int i) => (done & Bit(i)) == 0 && (done & needs[i]) == needs[i];
        var slot = new int[ops.Length];
        var step = new int[ops.Length];
        var lengths = new List<int>();
        for (int done = 0; done != all;)
        {
            int i = Array.FindIndex(ids, i => Ready(done, i));
            if (i < 0) throw new ArgumentException("Cycle in prerequisites");
            // A unique successor may take over a predecessor's slot. No
            // other operation will ever need the previous step as evidence.
            // Keep fork points separate. At a join, continue just one chain.
            int parent = layout == Layout.Chains ? Array.FindIndex(ids,
                p => (needs[i] & Bit(p)) != 0 && needs.Count(m => (m & Bit(p)) != 0) == 1) : -1;
            slot[i] = parent < 0 ? lengths.Count : slot[parent];
            if (parent < 0) lengths.Add(0);
            step[i] = lengths[slot[i]]++;
            done |= Bit(i);
        }

        if (payload != null && layout == Layout.Explicit)
            throw new ArgumentException("Payloads require a generic plan", nameof(layout));
        var code = new StringBuilder(payload == null ? "public" : "internal").Append(" static class Flow {\n");
        int methods = 0;
        void Open(string type, string constructor) => code.AppendLine(
            $"public sealed class {type} {{ internal readonly string Path; internal {constructor}(string path) => Path = path;");
        if (layout == Layout.Explicit)
        {
            code.AppendLine("public static S0 Start() => new(\"\");");
            var seen = new HashSet<int> { 0 };
            var todo = new Queue<int>();
            todo.Enqueue(0);
            while (todo.TryDequeue(out var done))
            {
                Open($"S{done}", $"S{done}");
                if (done == all) code.AppendLine("public string Finish() => Path;");
                foreach (int i in ids.Where(i => Ready(done, i)))
                {
                    int to = done | Bit(i);
                    string op = ops[i].Name;
                    code.AppendLine($"public S{to} {op}() => new(Path + \"{op} \");");
                    methods++;
                    if (seen.Add(to)) todo.Enqueue(to);
                    if (seen.Count > 4096) throw new InvalidOperationException("Explicit state budget exceeded");
                }
                code.AppendLine("}");
            }
        }
        else
        {
            // Only the receiver slots read or written by this operation need
            // concrete types. Inference carries every other slot through intact.
            var slots = Enumerable.Range(0, lengths.Count).ToArray();
            string Slots(Func<int, string> type) => $"Plan<{string.Join(",", slots.Select(type))}>";
            for (int k = 0; k <= lengths.Max(); k++) code.AppendLine($"public sealed class P{k} {{}}");
            string type = Slots(i => $"T{i}");
            string start = Slots(_ => "P0");
            string end = Slots(j => $"P{lengths[j]}");
            if (payload is null)
            {
                // Benchmark clients compile in a separate assembly.
                Open(type, "Plan");
                code.AppendLine("}");
                code.AppendLine($"public static {start} Start() => new(\"\");");
                code.AppendLine($"public static string Finish(this {end} s) => s.Path;");
            }
            else
            {
                // A source generator shares the client's assembly. An internal
                // constructor would let the client manufacture any state.
                code.AppendLine($$"""
                    private interface IState<T>
                    {
                        static abstract T New({{payload}} value);
                        {{payload}} Value { get; }
                    }
                    public sealed class {{type}} : IState<{{type}}>
                    {
                        private readonly {{payload}} value;
                        private Plan({{payload}} value) => this.value = value;
                        static {{type}} IState<{{type}}>.New({{payload}} value) => new(value);
                        {{payload}} IState<{{type}}>.Value => value;
                    }
                    private static T Create<T>({{payload}} value) where T : IState<T> => T.New(value);
                    private static {{payload}} Read<T>(T s) where T : IState<T> => s.Value;
                    public static {{start}} Start({{payload}} t) =>
                        Create<{{start}}>(t ?? throw new global::System.ArgumentNullException(nameof(t)));
                    public static {{payload}} Finish(this {{end}} s) => Read(s);

                    public static int Next(int done)
                    {
                        if ((done & ~{{all}}) != 0) throw new global::System.ArgumentOutOfRangeException(nameof(done));
                        global::System.ReadOnlySpan<int> needs = [{{string.Join(",", needs)}}];
                        int next = 0;
                        for (int i = 0; i < needs.Length; i++)
                        {
                            int bit = 1 << i;
                            if ((done & needs[i]) == needs[i]) next |= bit & ~done;
                            else if ((done & bit) != 0) throw new global::System.ArgumentOutOfRangeException(nameof(done));
                        }
                        return next;
                    }
                    """);
            }
            foreach (int i in ids)
            {
                var before = slots.Select(j => $"T{j}").ToArray();
                foreach (int p in ids.Where(p => (needs[i] & Bit(p)) != 0))
                    before[slot[p]] = $"P{step[p] + 1}";
                before[slot[i]] = $"P{step[i]}";
                string after = Slots(j => j == slot[i] ? $"P{step[i] + 1}" : before[j]);
                var free = before.Where(t => t[0] == 'T').ToArray();
                string args = free.Length == 0 ? "" : $"<{string.Join(",", free)}>";
                string op = ops[i].Name;
                string move = payload == null ? $"new(s.Path + \"{op} \")" : $"Create<{after}>(Read(s))";
                code.AppendLine($"public static {after} {op}{args}(this {Slots(j => before[j])} s) => {move};");
                methods++;
            }
        }
        return (code.AppendLine("}").ToString(), methods);
    }
}
