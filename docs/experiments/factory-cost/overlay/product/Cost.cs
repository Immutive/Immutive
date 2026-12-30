using FactorySimulator;
using System.Diagnostics;
using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var asm = typeof(Factory).Assembly;
var editor = asm.GetType("FactorySimulator.Editor", true)!;
var cell = asm.GetType("FactorySimulator.Cell", true)!;
var status = editor.GetProperty("Held")!;
var applied = editor.GetProperty("Committed")!;
var working = editor.GetProperty("Working")!;
var apply = editor.GetMethod("Apply")!;
var set = editor.GetMethod("Set")!;
var remove = editor.GetMethod("Remove")!;
object[] target = [Activator.CreateInstance(cell,"Machines",1,"")!];
object[] deleted = ["Machines",1];
object[] change = [Activator.CreateInstance(cell,"Rates",1,"Speed")!, "98"];
foreach (var (m,p) in new[] { (2,2),(8,2),(32,8),(256,16),(1024,4) })
{
    var draft = Workload.Create(m,p);
    foreach (string action in new[] { "apply", "remove" })
    {
        for (int i = -1; i < 3; i++)
        {
            var e = Activator.CreateInstance(editor,draft)!;
            if (action == "apply") set.Invoke(e, change);
            var method = action == "apply" ? apply : remove;
            var input = action == "apply" ? target : deleted;
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long a = Stopwatch.GetTimestamp();
            var result = method.Invoke(e,input);
            var ms = Stopwatch.GetElapsedTime(a).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            var before = (Draft)applied.GetValue(e)!;
            var after = (Draft)working.GetValue(e)!;
            bool held = (bool)status.GetValue(e)!;
            if (action == "apply" ? result is not true || held || before.Rates.Single(r => r.Id == 1).Speed != 98 :
                held != (m == 2) || after.Machines.Length != m-1 || after.Rates.Length != m*p-p ||
                after.Rates.Any(r => r.MachineId == 1) || !before.Rates.SequenceEqual(draft.Rates))
                throw new InvalidOperationException($"Wrong result {m} {action}");
            if (i >= 0) Console.WriteLine($"{args[0]} {m} {p} {action} {i} {ms:F5} {bytes}");
        }
    }
}
