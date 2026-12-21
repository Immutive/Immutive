using System.Diagnostics;
using System.Globalization;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;

internal static partial class Program
{
    // Both grids observe each operation on the same UI thread. This includes layout and
    // synchronous paint, but not compositor work on other threads.
    // 同じ UI スレッドの両表で、配置・同期描画を含めて測る。別スレッドの合成は含まない。
    private static void MeasureDesktop(int count)
    {
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 2),
            [.. Enumerable.Range(1, count).Select(i => new Parcel(i, i, 1))], 0m, null));
        var view = session.RowView(f => f.Parcels);
        var parcels = Shipment.StructureFields.Parcels;
        string priceId = session.FieldId(parcels.All().Price);
        string quantityId = session.FieldId(parcels.All().Quantity);
        int reads = 0;
        EditAccess Access(EditMember _) { reads++; return new(EditMode.Editable); }
        using var window = new Form { ClientSize = new Size(920, 230), ShowInTaskbar = false };
        FormsGrid native = null!;
        WpfGrid managed = null!;
        void Measure(string name, Action work)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            work();
            native.Refresh();
            managed.UpdateLayout();
            var elapsed = Stopwatch.GetElapsedTime(start);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine($"WinForms + WPF: {count} rows, {name}, {elapsed.TotalMilliseconds:F2} ms, {bytes} B (UI thread)");
        }

        Measure("create", () =>
        {
            native = FormsGrid.CreateView(session, parcels.Source, [], view, Access, CultureInfo.InvariantCulture);
            managed = WpfGrid.CreateView(session, parcels.Source, [], view, Access, CultureInfo.InvariantCulture);
            native.Dock = DockStyle.Fill;
            window.Controls.Add(native);
            window.Controls.Add(new ElementHost { Dock = DockStyle.Right, Width = 460, Child = managed });
            window.Show();
        });
        using (managed)
        {
            void Check(string expected)
            {
                managed.ScrollIntoView(managed.Items[0], managed.Columns[1]);
                managed.UpdateLayout();
                managed.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Assert(native.RowCount == count && managed.Items.Count == count && Equals(native[1, 0].Value, expected) &&
                    managed.Columns[1].GetCellContent(managed.Items[0]) is System.Windows.Controls.TextBlock { Text: var text } &&
                    text == expected, $"Both grids should show price {expected} for parcel 1");
            }
            Check("1");
            Measure("one cell", () => session.Fields.Parcels.ByKey(1).Price.Set(123m));
            Check("123");
            Measure("50 cells", () => session.Batch(fields =>
            {
                for (int i = 1; i <= 50; i++) fields.Parcels.ByKey(i).Price.Set(500m + i);
            }));
            Check("501");
            reads = 0;
            Measure("theme", () =>
            {
                native.StateColors = new(Color.Azure, Color.Khaki, Color.LightPink);
                managed.Resources["StructuralView.ChangedBackground"] = System.Windows.Media.Brushes.Azure;
            });
            Assert(reads == 0 && !native[1, 0].HasStyle && !native[1, count - 1].HasStyle,
                "A theme switch should not project the model or materialize cell styles");
            Check("501");
            Measure("rebuild rows", () => session.Fields.Parcels.Move(count, 0));
            Assert(Equals(native[0, 0].Value, count.ToString(CultureInfo.InvariantCulture)), "Moved row is visible");
            session.Revert();
            managed.UpdateLayout();
            Check("1");
            Assert(!session.HasChanges, "No changes before the header checks");
            CheckGridOperations(count, native, managed, view, priceId, quantityId, Measure);
        }
    }
}
