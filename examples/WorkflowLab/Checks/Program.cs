using System.Runtime.CompilerServices;
using WorkflowLab;
using static Workflows.Report;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

CheckDevice();
CheckImport();
CheckReports();
Console.WriteLine("Workflow Lab passed. Lost replies reconciled, invalid batches retained the prior total and reports matched the set oracle.");

static void CheckDevice()
{
    using var axis = new AxisSession();
    Check(axis.Move(12, 5, false, false) == Rejected);
    Check(axis.Move(12, 26, true, false) == Rejected);
    Check(axis.Move(101, 1, true, true) == Rejected);
    Check(axis.Moves == 0 && axis.Version == 0 && axis.Csv == "");
    Check(axis.Move(12, 5, true, true) == Uncertain);
    Check(axis.Csv == "tick,position\n0,0\n1,5\n2,10\n3,12\n");
    Check(axis.Pending && axis.Position == 0 && axis.ActualPosition == 12);
    Check(axis.Move(42, 1, true, false) == Busy);
    Check(axis.Reconcile() == Completed);
    Check(axis.Reconcile() == NotFound);
    Check(!axis.Pending && axis.Position == 12 && axis.Version == 1 && axis.Moves == 1);
    Check(axis.Move(0, 25, true, false) == Completed);
    Check(axis.Csv == "tick,position\n0,12\n1,0\n");
    Check(axis.Move(100, 25, true, true) == Uncertain);
    Check(axis.Position == 0 && axis.ActualPosition == 100 && axis.Moves == 3);
    Check(axis.Reconcile() == Completed);
    Check(axis.Position == 100 && axis.Moves == 3 && axis.Version == 3);
}

static void CheckImport()
{
    var data = new DataSession();
    Check(DataSession.Preview("3\r\n7\n0\n9").Select(row => row.Scaled).SequenceEqual([6L, 14L, 0L]));
    Check(DataSession.Preview("4\n-1\n2").Single() == ("4", 8L));
    Check(!DataSession.Preview("50000001").Any());
    Check(data.Add("10\r\n20\r\n30\r\n"));
    Check(data.Csv == "count,scaled_sum\n3,120\n");
    foreach (var (input, line) in new[] { ("", 1), ("00000000001", 1), ("3\n\n", 2), ("5\n-1\n6", 2), ("0\n1\n2147483648", 3) })
    {
        Check(!data.Add(input) && data.ErrorLine == line && data.Error == DataError.Number);
        Check(data.Batches == 1 && data.Count == 3 && data.Sum == 120);
    }
    Check(new DataSession().Add("0000000001"));
    Check(!data.Add("2\n49999939") && data.ErrorLine == 2 && data.Error == DataError.Limit);
    Check(data.Add("2\n49999938") && data.ErrorLine is null && data.Error == DataError.None);
    Check(data.Batches == 2 && data.Count == 5 && data.Sum == 100_000_000);
    Check(!data.Add("1") && data.Sum == 100_000_000);
}

static void CheckReports()
{
    static Inputs Summaries(int id, int revision, int size, int selected, int verified,
        int? otherId = null, int? otherRevision = null) =>
        new(new(new(id, revision, size), selected), new(new(otherId ?? id, otherRevision ?? revision, size), verified));

    var reports = new ReportSession();
    Check(!reports.Publish(Summaries(1, 1, 10, 6, 10, 2)) && reports.Error == ReportError.Source);
    Check(!reports.Publish(Summaries(1, 1, 10, 6, 10, 1, 2)) && reports.Error == ReportError.Source);
    Check(!reports.Publish(Summaries(1, 1, 10, 11, 10)) && reports.Error == ReportError.Counts);
    Check(!reports.Publish(Summaries(1, 1, 10, 6, 4)) && reports.Error == ReportError.Ambiguous);
    Check(reports.Preview(Summaries(1, 1, 10, 6, 10)) == 6 && reports.Error == ReportError.None);
    Check(reports.Both is null && reports.Csv == "" && reports.Revision == 0);
    Check(reports.Publish(Summaries(1, 1, 10, 6, 10)));
    Check(reports.Preview(Summaries(1, 1, 10, 6, 10)) is null && reports.Error == ReportError.Revision);
    Check(!reports.Publish(Summaries(1, 1, 10, 7, 10)) && reports.Error == ReportError.Revision);
    Check(reports.Csv == "population,revision,size,selected_and_verified\n1,1,10,6\n");
    Check(reports.Publish(Summaries(1, 2, 10, 0, 2)) && reports.Both == 0);
    Check(!reports.Publish(Summaries(1, 1, 10, 6, 10)) && reports.Both == 0 && reports.Revision == 2);

    // Enumerate pairs of real subsets instead of repeating the rule's arithmetic.
    for (int size = 0; size <= 6; size++)
    {
        var sets = Enumerable.Range(0, 1 << size);
        var pairs = from a in sets from b in sets
                    group int.PopCount(a & b) by (Selected: int.PopCount(a), Verified: int.PopCount(b));
        foreach (var pair in pairs)
        {
            int? expected = pair.Distinct().Count() == 1 ? pair.First() : null;
            Check(reports.Preview(Summaries(1, 3, size, pair.Key.Selected, pair.Key.Verified)) == expected);
        }
    }
    Check(reports.Both == 0 && reports.Revision == 2);
}

static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? expression = null)
{
    if (!ok) throw new InvalidOperationException(expression);
}
