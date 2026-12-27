using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using W = System.Windows.Controls;

internal static partial class Program
{
    // Raw observations, not performance assertions. JSON keeps locale and rounding out of comparisons.
    // 初期化・同期通知・明示描画を分ける。独立 Project は同期処理の内訳として加算しない。
    private static void GridTiming(object value) => Console.WriteLine("GRID_TIMING " + JsonSerializer.Serialize(value));

    private static void MeasureGridTimings(int count)
    {
        const int warmups = 2, rounds = 9;
        var culture = CultureInfo.InvariantCulture;
        GridTiming(new { phase = "environment", count, warmups, rounds,
            runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(), stopwatchFrequency = Stopwatch.Frequency,
            allocation = "current UI thread only", retained = "managed live heap delta including framework caches; native memory excluded",
            validation = "manual callback only, nested in UI notification; declared validation not isolated",
            projection = "independent replay, not an additive notification component",
            presentation = "explicit Refresh, UpdateLayout and dispatcher idle; not physical display completion" });

        for (int round = -warmups; round < rounds; round++) RunRound(round);

        void RunRound(int round)
        {
            bool warmup = round < 0, formsFirst = (round & 1) == 0;
            string order = formsFirst ? "forms-wpf" : "wpf-forms";
            long heapBefore = GC.GetTotalMemory(true);
            long initBytes = GC.GetAllocatedBytesForCurrentThread(), initStart = Stopwatch.GetTimestamp();
            var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
                [.. Enumerable.Range(1, count).Select(i => new Parcel(i, i, 1))], 0m, null));
            var parcels = Shipment.StructureFields.Parcels;
            var target = session.Fields.Parcels.ByKey(count);
            var dependent = session.Fields.Parcels.ByKey(count - 1).Quantity;
            var problem = target.Quantity.Problem("Review quantity");
            var dependentProblem = dependent.Problem("Review related quantity");
            long validationTicks = 0, validationBytes = 0;
            int validations = 0, leftVisits = 0, rightVisits = 0, leftSources = 0, rightSources = 0;
            int leftAccess = 0, rightAccess = 0;
            session.ValidateWith(_ =>
            {
                long begin = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread();
                validations++;
                EditProblem[] result = target.Quantity.Value == 3 ? [problem, dependentProblem] : [problem];
                validationBytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                validationTicks += Stopwatch.GetTimestamp() - begin;
                return result;
            });
            EditAccess Access(EditMember member) => member.Address == dependentProblem.Target && target.Quantity.Value == 3
                ? new(EditMode.ReadOnly, AllowCopy: false) : new(EditMode.Editable);
            EditAccess LeftAccess(EditMember member) { leftAccess++; return Access(member); }
            EditAccess RightAccess(EditMember member) { rightAccess++; return Access(member); }
            var left = session.RowView(f => { leftSources++; return f.Parcels; }, filter: _ => { leftVisits++; return true; });
            var right = session.RowView(f => { rightSources++; return f.Parcels; }, filter: _ => { rightVisits++; return true; });
            string price = session.FieldId(parcels.All().Price);
            string quantity = session.FieldId(parcels.All().Quantity);
            string condition = ">" + (count / 2).ToString(culture);
            foreach (var view in new[] { left, right })
            {
                view.Sort(price, true);
                Assert(view.Filter(price, condition), "Timing price filter");
            }

            long notified = 0, firstDone = 0, secondDone = 0, notifiedBytes = 0, firstBytes = 0, secondBytes = 0;
            int notifications = 0;
            session.Changed += (_, _) =>
            {
                notifications++;
                notified = Stopwatch.GetTimestamp();
                notifiedBytes = GC.GetAllocatedBytesForCurrentThread();
            };
            void FirstDone(object? sender, EventArgs args)
            {
                firstDone = Stopwatch.GetTimestamp();
                firstBytes = GC.GetAllocatedBytesForCurrentThread();
            }
            void SecondDone(object? sender, EventArgs args)
            {
                secondDone = Stopwatch.GetTimestamp();
                secondBytes = GC.GetAllocatedBytesForCurrentThread();
            }
            FormsGrid native;
            WpfGrid managed;
            if (formsFirst)
            {
                native = FormsGrid.CreateView(session, parcels.Source, [], left, LeftAccess, culture);
                session.Changed += FirstDone;
                managed = WpfGrid.CreateView(session, parcels.Source, [], right, RightAccess, culture);
            }
            else
            {
                managed = WpfGrid.CreateView(session, parcels.Source, [], right, RightAccess, culture);
                session.Changed += FirstDone;
                native = FormsGrid.CreateView(session, parcels.Source, [], left, LeftAccess, culture);
            }
            session.Changed += SecondDone;
            using var nativeLifetime = native;
            using var managedLifetime = managed;
            using var window = new Form { ClientSize = new Size(920, 230), ShowInTaskbar = false };
            native.Dock = DockStyle.Fill;
            window.Controls.Add(native);
            window.Controls.Add(new ElementHost { Dock = DockStyle.Right, Width = 460, Child = managed });
            window.Show();
            void Idle() => managed.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Idle();
            long initDone = Stopwatch.GetTimestamp(), initAllocated = GC.GetAllocatedBytesForCurrentThread() - initBytes;
            long retainedBytes = GC.GetTotalMemory(true) - heapBefore;
            GridTiming(new { phase = "init", count, round, warmup, order,
                ms = Milliseconds(initDone - initStart), allocatedBytes = initAllocated, retainedManagedBytes = retainedBytes });
            int paints = 0;
            native.CellPainting += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex >= 0) paints++; };
            // Public properties on the native WPF item model permit checking unrealized rows too.
            var textProperty = ((Array)managed.Items[0]).GetValue(0)!.GetType().GetProperty("Text")!;
            string Text(int row, int column) => (string)textProperty.GetValue(((Array)managed.Items[row]).GetValue(column))!;

            string[] cases = ["quantity", "reorder", "exclude", "dependent", "batch"];
            if (!formsFirst) Array.Reverse(cases);
            foreach (string name in cases)
            {
                // Reset and assertions are deliberately outside the measured interval.
                session.Revert();
                native.ClearSelection();
                managed.SelectedCells.Clear();
                native.CurrentCell = native[0, 0];
                native[0, 0].Selected = true;
                managed.SelectedCells.Add(new W.DataGridCellInfo(managed.Items[0], managed.Columns[0]));
                Idle();
                Assert(native.CopySelection() == count.ToString(culture) && managed.CopySelection() == count.ToString(culture),
                    "Timing baseline selection");
                notifications = validations = leftVisits = rightVisits = leftSources = rightSources = leftAccess = rightAccess = 0;
                validationTicks = validationBytes = 0;
                notified = firstDone = secondDone = 0;
                long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                switch (name)
                {
                    case "quantity": target.Quantity.Set(2); break;
                    case "reorder": target.Price.Set(count - 1.5m); break;
                    case "exclude": target.Price.Set(count / 2); break;
                    case "dependent": target.Quantity.Set(3); break;
                    case "batch":
                        session.Batch(fields =>
                        {
                            for (int key = count - 9; key <= count; key++) fields.Parcels.ByKey(key).Quantity.Set(2);
                        });
                        break;
                }
                long changed = Stopwatch.GetTimestamp(), changedBytes = GC.GetAllocatedBytesForCurrentThread();
                var counts = (notifications, validations, leftVisits, rightVisits, leftSources, rightSources, leftAccess, rightAccess);
                long callbackTicks = validationTicks, callbackBytes = validationBytes;
                paints = 0;
                long refreshAllocated = GC.GetAllocatedBytesForCurrentThread(), refreshStart = Stopwatch.GetTimestamp();
                native.Refresh();
                long refreshed = Stopwatch.GetTimestamp(), refreshedBytes = GC.GetAllocatedBytesForCurrentThread();
                int refreshedCells = paints;
                managed.UpdateLayout();
                long laidOut = Stopwatch.GetTimestamp(), layoutBytes = GC.GetAllocatedBytesForCurrentThread();
                Idle();
                long idle = Stopwatch.GetTimestamp(), idleBytes = GC.GetAllocatedBytesForCurrentThread();
                Assert(notifications == 1 && start <= notified && notified <= firstDone && firstDone <= secondDone && secondDone <= changed,
                    "Timing single synchronous notification in subscription order");
                GridTiming(new { phase = "update", count, round, warmup, order, operation = name,
                    syncMs = Milliseconds(changed - start), allocatedBytes = changedBytes - allocated,
                    beforeNotifyMs = Milliseconds(notified - start), beforeNotifyBytes = notifiedBytes - allocated,
                    formsMs = Milliseconds(formsFirst ? firstDone - notified : secondDone - firstDone),
                    formsBytes = formsFirst ? firstBytes - notifiedBytes : secondBytes - firstBytes,
                    wpfMs = Milliseconds(formsFirst ? secondDone - firstDone : firstDone - notified),
                    wpfBytes = formsFirst ? secondBytes - firstBytes : firstBytes - notifiedBytes,
                    manualValidationMs = Milliseconds(callbackTicks), manualValidationBytes = callbackBytes,
                    refreshMs = Milliseconds(refreshed - refreshStart), refreshBytes = refreshedBytes - refreshAllocated, paints = refreshedCells,
                    layoutMs = Milliseconds(laidOut - refreshed), layoutBytes = layoutBytes - refreshedBytes,
                    idleMs = Milliseconds(idle - laidOut), idleBytes = idleBytes - layoutBytes,
                    counts = new { counts.notifications, counts.validations, counts.leftVisits, counts.rightVisits,
                        counts.leftSources, counts.rightSources, counts.leftAccess, counts.rightAccess } });

                decimal ExpectedPrice(int key) => key == count && name == "reorder" ? count - 1.5m
                    : key == count && name == "exclude" ? count / 2 : key;
                int ExpectedQuantity(int key) => key == count && name == "dependent" ? 3
                    : (key == count && name == "quantity") || (name == "batch" && key > count - 10) ? 2 : 1;
                int[] expected = Enumerable.Range(1, count).Where(key => ExpectedPrice(key) > count / 2)
                    .OrderByDescending(ExpectedPrice).ToArray();
                Assert(session.Fields.Parcels.Keys().SequenceEqual(Enumerable.Range(1, count)), "Timing storage order unchanged");
                Assert(native.RowCount == expected.Length && managed.Items.Count == expected.Length, "Timing filtered row count");
                for (int i = 0; i < expected.Length; i++)
                {
                    int key = expected[i];
                    string[] values = [key.ToString(culture), ExpectedPrice(key).ToString(culture),
                        ExpectedQuantity(key).ToString(culture), (ExpectedPrice(key) * ExpectedQuantity(key)).ToString(culture)];
                    for (int c = 0; c < values.Length; c++)
                    {
                        Assert(Equals(native[c, i].Value, values[c]) && Text(i, c) == values[c], "Timing complete native row result");
                        if (i < 2)
                            Assert(managed.Columns[c].GetCellContent(managed.Items[i]) is W.TextBlock block &&
                                block.Text == values[c], "Timing visible WPF binding after layout");
                    }
                }
                string? selected = name == "exclude" ? null : count.ToString(culture);
                Assert(native.CopySelection() == selected && managed.CopySelection() == selected, "Timing selection follows identity");
                Assert(native.TryReveal(problem) == (name != "exclude") && managed.TryReveal(problem) == (name != "exclude"),
                    "Timing diagnostic follows visible identity");
                bool related = name == "dependent";
                Assert(left.CanQuery(quantity) == !related && right.CanQuery(quantity) == !related,
                    "One denied quantity changes query access for the entire column");
                Assert(native.TryReveal(dependentProblem) == related && managed.TryReveal(dependentProblem) == related,
                    "Timing other row diagnostic update");
                int dependentRow = Array.IndexOf(expected, count - 1);
                Assert(native[2, dependentRow].ReadOnly == related &&
                    native[2, dependentRow].ErrorText == (related ? dependentProblem.Message : ""), "Timing other row native access");
                if (related)
                {
                    // Revealing a diagnostic moves focus. Select the protected cell explicitly for copying.
                    Assert(native.CurrentCell == native[2, dependentRow] && managed.CurrentItem == managed.Items[dependentRow] &&
                        managed.CurrentColumn == managed.Columns[2], "Timing other row diagnostic focus");
                    native.ClearSelection();
                    managed.SelectedCells.Clear();
                    native[2, dependentRow].Selected = true;
                    managed.SelectedCells.Add(managed.CurrentCell);
                    Assert(native.CopySelection() == null && managed.CopySelection() == null, "Timing other row copy access");
                }

                // Replay the same projection separately. It includes full row access/query work,
                // but excludes native rendering and must not be subtracted from the update above.
                leftVisits = leftSources = leftAccess = 0;
                allocated = GC.GetAllocatedBytesForCurrentThread();
                start = Stopwatch.GetTimestamp();
                var projected = left.Project(session.Fields.Parcels, LeftAccess, culture: culture)!;
                long projectedAt = Stopwatch.GetTimestamp(), projectedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Assert(projected.Select(row => row.Key).SequenceEqual(expected), "Timing independent projection agreement");
                GridTiming(new { phase = "project", count, round, warmup, order, operation = name,
                    ms = Milliseconds(projectedAt - start), allocatedBytes = projectedBytes,
                    visits = leftVisits, sources = leftSources, access = leftAccess, rows = projected.Count });
            }
        }
    }

    private static double Milliseconds(long ticks) => ticks * 1000d / Stopwatch.Frequency;
}
