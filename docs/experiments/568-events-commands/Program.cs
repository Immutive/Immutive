using Trial;
if (args is ["--review"])
{
    Contracts.Run();
    await Values.Run().WaitAsync(TimeSpan.FromSeconds(15));
    Boundary.Run();
    Trial.Legacy.Corpus.Run();
    ReportChecks.Run();
    DriveChecks.Run();
    Plant.Run();
    return;
}
await Example.Run().WaitAsync(TimeSpan.FromSeconds(15));
Plant.Run();
Atomicity.Run();
await Interruption.Run();
await ThreadTests.Run();
await Values.Run().WaitAsync(TimeSpan.FromSeconds(15));
ReportChecks.Run();
Boundary.Run();
if (args.Contains("--measure")) Measurement.Run();
