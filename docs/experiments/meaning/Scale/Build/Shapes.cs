using System.Text;

internal sealed record Shapes(string[] Files, int Inputs, int Functions, int Calls, int Operations)
{
    public static Shapes Scalar(string shape, int n)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        int inputs = shape == "inputs" ? n : 1;
        int classes = shape == "many" ? n : 1;
        int methods = shape switch
        {
            "inputs" or "ops" => 1,
            "chain" or "wide" or "dense" => n,
            "many" => 8,
            _ => throw new ArgumentException("Choose inputs, ops, chain, wide, dense or many.")
        };
        int calls = 0, operations = 0;
        var names = Enumerable.Range(0, inputs).Select(i => $"X{i}").ToArray();
        var files = new List<string> { $"internal readonly record struct State(int {string.Join(", int ", names)});" };
        for (int c = 0; c < classes; c++)
        {
            var b = new StringBuilder($"[Derive] internal static partial class Calc{c}\n{{\n");
            for (int i = 0; i < methods; i++)
            {
                b.Append($"    public static int F{i}(State s) ");
                if (shape == "ops")
                {
                    b.AppendLine("{ int v = s.X0;");
                    for (int j = 0; j < n; j++) b.AppendLine("        v = v + 1;");
                    b.AppendLine("        return v; }");
                    operations += n;
                    continue;
                }
                int fan = shape switch { "wide" => 0, "dense" => i, _ => Math.Min(i, 1) };
                var terms = fan == 0 ? names.Select(name => "s." + name)
                    : Enumerable.Range(i - fan, fan).Select(j => $"F{j}(s)");
                b.AppendLine($"=> {string.Join(" + ", terms)} + {i + 1};");
                calls += fan;
                operations += fan == 0 ? inputs : fan;
            }
            files.Add(b.AppendLine("}").ToString());
        }
        return new Shapes(files.ToArray(), inputs, methods * classes, calls, operations);
    }
}
