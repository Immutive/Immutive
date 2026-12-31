using System.Globalization;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;

namespace Workflows;

internal static class Program
{
    private const string Usage = """
        Use new for VERSION with an unused folder. Reopen with a numeric version.
        grid   FOLDER VERSION TEAM JOB UNITS
        device FOLDER VERSION TARGET SPEED closed|open
        import FOLDER VERSION READINGS_FILE
        report FOLDER VERSION POPULATION_ID REVISION SIZE SELECTED VERIFIED
        """;

    public static int Main(string[] args)
    {
        if (args is ["--help"]) { Console.WriteLine(Usage); return 0; }
        try
        {
            if (args.Length < 4) throw new ArgumentException(Usage);
            string folder = args[1];
            bool create = args[2] == "new";
            long version = create ? 0 : long.Parse(args[2], NumberStyles.None, CultureInfo.InvariantCulture);
            int Number(int i) => int.Parse(args[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

            switch (args[0], args.Length)
            {
                case ("grid", 6):
                    return Run(folder, create, version, "grid", Grid.Transition,
                        [new Grid.Edit(Number(3), Number(4), Number(5))], Grid.Render);
                case ("device", 6) when args[5] is "closed" or "open":
                    return Run(folder, create, version, "device", Device.Transition,
                        [new Device.Move(Number(3), Number(4), args[5] == "closed")], Device.Simulate);
                case ("import", 4):
                    return Run(folder, create, version, "import", Import.Transition, Import.Read(args[3]), Import.Render);
                case ("report", 8):
                    var source = new Report.Source(Number(3), Number(4), Number(5));
                    var counts = new Report.Inputs(new(source, Number(6)), new(source, Number(7)));
                    return Run(folder, create, version, "report", Report.Transition, [counts], Report.Render);
                default:
                    throw new ArgumentException(Usage);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or FormatException
            or ArgumentException or UnauthorizedAccessException or OverflowException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    internal static int Run<S, I, E>(
        string folder, bool create, long version, string resource, Transition<S, I, E> transition,
        IEnumerable<I> inputs, Func<E, string> render)
        where S : notnull where I : notnull where E : notnull
    {
        if (create)
        {
            if (version != 0 || Directory.CreateDirectory(folder).EnumerateFileSystemInfos().Any())
                throw new InvalidDataException("Use a new, empty folder. To reopen, specify a numeric version.");
        }
        var path = Path.Combine(folder, "state.log");
        using var journal = create
            ? OperationJournal<S, I, E>.CreateFile(path, resource, transition.Initial)
            : OperationJournal<S, I, E>.OpenFile(path, resource, transition.Initial);
        var operation = transition.AsOperation(resource + "/v1");
        var output = new Output<E>(folder, render);
        var app = operation.Bind(journal, output);

        var receipt = output.Inspect(journal);
        if (receipt != null && (app.RequestReview(receipt.Key, receipt.Version).Status != ExecutionStatus.NeedsReview ||
            app.Resolve(receipt).Status != ExecutionStatus.Completed))
            throw new InvalidDataException("Cannot reconcile this request. Check its key, version and definition.");

        long pages = 0;
        foreach (var input in inputs)
        {
            if (version < 0 || version > app.Current.Version || version == long.MaxValue)
                throw new InvalidDataException($"Invalid version. Current version {app.Current.Version}.");
            string id = Output<E>.Id(version);
            var result = app.Execute(id, version, input);
            if (result.Status != ExecutionStatus.Completed)
            {
                Console.Error.WriteLine($"{result.Status} at {id}. {result.Error} Current version {app.Current.Version}.");
                return 1;
            }
            pages++;
            version++;
        }
        if (pages == 0) throw new InvalidDataException("No readings supplied.");
        Console.WriteLine($"{resource} completed {pages}, current version {app.Current.Version}");
        return 0;
    }
}
