using FactorySimulator;
using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Components.Rendering;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
bool product = args is ["--product"];
var methods = product ? [Route.Current] : Enum.GetValues<Route>();
foreach (var method in methods)
{
    Editor.Method = method;
    GridChecks.Run();
    Recovery.Check();
}
Console.WriteLine("machines,products,selected,trial,method,convert,edit,draft,validate,model,calculate,paste,render,total,pasteB,renderB,builds,checks,schema,schemaB");
foreach (var (m, p, n) in new[] { (2, 2, 2), (64, 4, 64), (256, 16, 8), (256, 16, 256) })
{
    var source = Workload.Create(m, p);
    var ids = Enumerable.Range(0, n).Reverse().Select(i => i * p + 1).ToArray();
    var text = string.Join("\n", ids.Select((id, i) => $"A\t{98 + i % 2}.00"));
    // Descending keys assign 99 to odd machines in step 1, 98 to even machines in step 2.
    var output = Math.Min(100 * m / 2 - n / 2, 110 * m / 2 - 12 * n / 2) * 480m;
    for (int round = -1; round < (product ? 3 : 6); round++)
    {
        for (int j = 0; j < methods.Length; j++)
        {
            Editor.Method = methods[(round + 3 + (round % 2 == 0 ? j : 2 - j)) % methods.Length];
            var e = new Editor(source);
            var view = new Workspace();
            view.Prepare(e, ids, text);
            Meter.Clear();
            var b = GC.GetAllocatedBytesForCurrentThread();
            var t = Stopwatch.GetTimestamp();
            view.Submit();
            var mid = Stopwatch.GetTimestamp();
            var c = GC.GetAllocatedBytesForCurrentThread();
            view.Draw();
            var end = Stopwatch.GetTimestamp();
            var d = GC.GetAllocatedBytesForCurrentThread();
            if (Meter.Calls[5] != (Editor.Method == Route.Hand ? 0 : 2) || e.Revision != 1 || e.Held || e.Preview.Output != output || e.Pending.Count != n ||
                !e.Working.Rates.SequenceEqual(source.Rates.Select((r, i) => i % p == 0 && i / p < n
                    ? r with { Speed = 99 - (i / p) % 2 } : r)) ||
                e.Read(new("Rates", 1, "Speed")) != "99.00" ||
                Meter.Calls[(int)Phase.Validate] != 3 || Meter.Calls[(int)Phase.Draft] != (Editor.Method == Route.Hand ? 1 : 2))
                throw new Exception($"Unexpected result {Editor.Method} {m}/{n} {e.Preview.Output} expected {output}");
            if (round < 0) continue;
            static string Ms(long ticks) => (1000.0 * ticks / Stopwatch.Frequency).ToString("F6");
            var v = Meter.Ticks;
            Console.WriteLine(string.Join(",", m,p,n,round,Editor.Method,Ms(v[0]),Ms(mid-t-v.Sum()),
                Ms(v[1]),Ms(v[2]),Ms(v[3]),Ms(v[4]),Ms(mid-t),Ms(end-mid),Ms(end-t),c-b,d-c,Meter.Calls[1],Meter.Calls[2],Ms(v[5]),Meter.SchemaBytes));
        }
    }
}

namespace FactorySimulator
{
    public partial class Workspace
    {
        internal void Prepare(Editor e, int[] ids, string text)
        {
            edit = e;
            reverse = true;
            tab = "table";
            selection.UnionWith(ids);
            targets = ids;
            buffer = text;
            copiedAt = e.Revision;
        }

        internal void Submit() => PasteRows();

        internal void Draw()
        {
            using var tree = new RenderTreeBuilder();
            BuildRenderTree(tree);
        }
    }
}
