using Trial;
await Example.Run().WaitAsync(TimeSpan.FromSeconds(15));
Plant.Run();
Atomicity.Run();
await Interruption.Run();
await ThreadTests.Run();
await Values.Run().WaitAsync(TimeSpan.FromSeconds(15));
ReportModel.Run();
Boundary.Run();
