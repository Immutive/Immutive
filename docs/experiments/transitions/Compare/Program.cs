using static Domain;

if (args is ["time"]) { Timing.Run(); return; }
if (args.Length != 0) throw new ArgumentException();

foreach (var engine in Enum.GetValues<Engine>())
{
    var session = Start(engine);
    foreach (int units in Mix)
        Require(Expected(session.State, units) == session.Adjust(units));
    Require(session.State == 0);
    Console.WriteLine(engine + " OK");
}
Checks.Run();
