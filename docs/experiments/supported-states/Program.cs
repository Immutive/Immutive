using Supported;

if (args is ["check", var folder])
{
    Directory.CreateDirectory(folder);
    BusinessTests.Run();
    AdmissionTests.Run();
    Graphs.Run(folder);
    Console.WriteLine("Business boundaries, admission and crash graphs passed.");
}
else if (args is ["disk", ..])
{
    Disk.Run(args[1..]);
}
else if (args is ["measure"])
{
    Measurements.Run();
}
else if (args.Length == 0)
{
    Demo.Run();
}
else throw new ArgumentException("Use check <folder> or measure.");
