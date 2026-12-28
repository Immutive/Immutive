using System.Text.Json;

// Case output is convenient for comparing two separately compiled diagrams.
var examples = Example.Cases(args.Contains("--gross"));
if (args is ["--flow", var path, ..])
{
    File.WriteAllText(path, JsonSerializer.Serialize(examples));
    return;
}
Correctness.Run();
var report = Memory.Run();
if (args is ["--report", var file]) File.WriteAllText(file, JsonSerializer.Serialize(report));
