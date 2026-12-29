namespace Supported;

internal static class Demo
{
    public static void Run()
    {
        Show(Fixtures.Edit, Guarantee.Overwrite);
        Show(Fixtures.Device, Guarantee.Keyed);
        Show(Fixtures.Device, Guarantee.None);
        Show(Fixtures.Import, Guarantee.Keyed);
        Show(Fixtures.Report, Guarantee.Overwrite);
    }

    private static void Show<S, I, E>(Example<S, I, E> job, Guarantee contract)
        where S : struct where I : struct where E : struct
    {
        var port = new MemoryPort<S, I, E>(Keyed: contract == Guarantee.Keyed, DropNextReply: true);
        var result = Work<S, I, E>.RunNew(ref port, 1, job.Initial, job.Input, job.Decide, contract);
        if (result.Error != null) throw new InvalidOperationException(result.Error);

        // The port performed the effect. The application did not get a receipt.
        // Reload from the journal alone, even if the process was replaced.
        var outcome = result.Status == Phase.Uncertain
            ? Work<S, I, E>.Resume(ref port, port.Saved)
            : result.Status;
        Console.WriteLine($"{job.Name} ({contract}) {result.Status} -> {outcome}, writes={port.Writes}, last confirmed={port.Saved.Current}");
    }
}
