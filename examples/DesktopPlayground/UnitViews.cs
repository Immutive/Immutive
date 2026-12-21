using System.Globalization;
using System.Windows.Automation;
using EditingDomain;
using Immutive.StructuralView.Editing;
using Forms = Immutive.StructuralView.WinForms;
using Wpf = Immutive.StructuralView.Wpf;
using W = System.Windows.Controls;

internal static partial class Program
{
    private static void CheckSeconds()
    {
        var original = new TimingLog([new(7, 1500), new(8, 1501)], "A");
        var session = TimingLog.StructureSchema.BeginEdit(original);
        session.EnableHistory(8);
        var ms = session.Fields.Samples.ByKey(7).Milliseconds;
        var units = TimingLog.Seconds(ms);
        var culture = CultureInfo.InvariantCulture;
        var samples = TimingLog.StructureFields.Samples.Source;
        using var form = Forms.StructureEditor.Create(session, culture: culture, conversions: units);
        using var view = Wpf.StructureEditor.Create(session, culture: culture, conversions: units);
        var query = session.RowView(f => f.Samples);
        using var left = Forms.StructureGrid.CreateView(session, samples, [], query, culture: culture, conversions: units);
        using var right = Wpf.StructureGrid.CreateView(session, samples, [], query, culture: culture, conversions: units);

        var input = ((FlowLayoutPanel)form.Controls[0]).Controls.OfType<FlowLayoutPanel>()
            .SelectMany(p => p.Controls.OfType<TextBox>()).First(t => t.AccessibleName == "Milliseconds (s)");
        var other = ((W.StackPanel)((W.ScrollViewer)view.Content).Content).Children.OfType<W.StackPanel>()
            .SelectMany(p => p.Children.OfType<W.TextBox>()).First(t => AutomationProperties.GetName(t) == "Milliseconds (s)");
        int index = left.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == "Milliseconds (s)").Index;
        void Select()
        {
            right.Measure(new System.Windows.Size(480, 220));
            right.Arrange(new System.Windows.Rect(0, 0, 480, 220));
            right.UpdateLayout();
            left.ClearSelection();
            left.Rows[0].Cells[index].Selected = true;
            right.SelectedCells.Clear();
            right.SelectedCells.Add(new W.DataGridCellInfo(right.Items[0], right.Columns[index]));
        }
        Select();
        Assert(input.Text == "1.5" && other.Text == "1.5" && left.CopySelection() == "1.5" &&
            right.CopySelection() == "1.5", "Seconds in both forms and grids");
        input.Text = "0.0005";
        Assert(ms.InvalidUnit == "s" && other.Text == "0.0005" && ms.Value == 1500, "Keep raw seconds");
        other.Text = "2.25";
        Assert(input.Text == "2.25" && ms.Value == 2250 && !session.HasInvalidInput, "Store milliseconds");
        Select();
        Assert(left.PasteSelection("3\r\n0.0005") == PasteResult.Invalid && ms.Value == 2250 &&
            right.PasteSelection("2.5") == PasteResult.Applied && input.Text == "2.5" &&
            session.Undo() && other.Text == "2.25", "Atomic conversion and history");
        Assert(query.Filter(ms.Id, ">=2250") && left.RowCount == 1 && right.Items.Count == 1 &&
            left.Columns[index].HeaderText.Contains("Filter in stored units") &&
            Equals(right.Columns[index].Header, left.Columns[index].HeaderText), "Filter seconds using the stored milliseconds");
        Select();
        Assert(left.CopySelection() == "2.25" && right.CopySelection() == "2.25", "Only 2250 ms matches the condition");
        query.Clear();
        int saves = 0;
        Assert(session.CommitAsync((candidate, _) =>
        {
            saves++;
            return Task.FromResult<TimingLog?>(candidate);
        }).GetAwaiter().GetResult() && saves == 1 && session.Original.Samples[0].Milliseconds == 2250 &&
            session.Original.Samples[1].Milliseconds == 1501 && original.Samples[0].Milliseconds == 1500,
            "Save one converted value");
        Console.WriteLine("Windows: seconds, milliseconds, invalid input, paste and storage");
    }
}
