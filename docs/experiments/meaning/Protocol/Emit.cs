using System.Text;
using Microsoft.CodeAnalysis.CSharp;

record Op(string Name, params string[] After);
enum Layout { Explicit, Factored, Chains }

// Every operation occurs once. Each prefix denotes a downward-closed set of
// completed operations. Two orders reaching the same set have the same future.
static class Emit
{
    public static (string Source, int Methods) Api(Op[] ops, Layout layout)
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

        // Clients compile against this assembly. Constructors stay internal.
        var code = new StringBuilder("public static class Flow {\n");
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
            Open(Slots(i => $"T{i}"), "Plan");
            code.AppendLine("}");
            code.AppendLine($"public static {Slots(_ => "P0")} Start() => new(\"\");");
            code.AppendLine($"public static string Finish(this {Slots(j => $"P{lengths[j]}")} s) => s.Path;");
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
                code.AppendLine($"public static {after} {op}{args}(this {Slots(j => before[j])} s) => new(s.Path + \"{op} \");");
                methods++;
            }
        }
        return (code.AppendLine("}").ToString(), methods);
    }
}
