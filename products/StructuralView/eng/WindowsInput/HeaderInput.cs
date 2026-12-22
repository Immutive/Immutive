using System.Diagnostics;
using System.Globalization;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;

internal static partial class Program
{
    private static void CheckHeaderInput(Action<Point> activate, bool enlarged = false)
    {
        var original = new Shipment(new(1, 2),
            [.. Enumerable.Range(1, 10000).Select(i => new Parcel(i, i, 1))], 0m, null);
        var session = Shipment.StructureSchema.BeginEdit(original);
        var parcels = Shipment.StructureFields.Parcels;
        var price = session.FieldId(parcels.All().Price);
        var view = session.RowView(f => f.Parcels, r => r.Price.Value, descending: true,
            filter: r => r.Price.Value > 9950, group: r => r.Price.Value > 9975 ? "A" : "B");
        using var left = FormsGrid.CreateView(session, parcels.Source, [], view, culture: CultureInfo.InvariantCulture);
        using var right = WpfGrid.CreateView(session, parcels.Source, [], view, culture: CultureInfo.InvariantCulture);
        var area = Screen.PrimaryScreen!.WorkingArea;
        using var window = new Form
        {
            StartPosition = FormStartPosition.Manual, TopMost = true, ShowInTaskbar = false,
            Bounds = new Rectangle(area.Left + 8, area.Top + 8, Math.Min(800, area.Width - 16), Math.Min(300, area.Height - 16))
        };
        left.Dock = DockStyle.Fill;
        var bridge = new ElementHost { Child = right, Dock = DockStyle.Right, Width = window.ClientSize.Width / 2 };
        window.Controls.Add(left);
        window.Controls.Add(bridge);
        var native = left.Columns.Cast<DataGridViewColumn>().Single(c => c.HeaderText == "Price");
        var managed = right.Columns.Single(c => Equals(c.Header, "Price"));
        int changes = 0, edits = 0;
        view.Changed += (_, _) => changes++;
        session.Changed += (_, _) => edits++;
        using var large = new Font(left.Font.FontFamily, left.Font.SizeInPoints * 1.5f);
        if (enlarged)
        {
            left.Font = large;
            left.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            right.FontSize *= 1.5;
        }
        window.Show();
        window.Activate();

        DataGridColumnHeader? FindHeader(System.Windows.DependencyObject root)
        {
            if (root is DataGridColumnHeader header && header.Column == managed) return header;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (FindHeader(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
            return null;
        }

        // Pump real input and layout messages. Check the result, even when a provider reports success.
        // 実際の入力と配置が反映されるまで待つ。操作の成否は表示結果で判定する。
        DataGridColumnHeader Check(int count, int first, int priority, string expected)
        {
            var timer = Stopwatch.StartNew();
            string? formsName, wpfName, formsValue, wpfValue;
            do
            {
                Application.DoEvents();
                right.UpdateLayout();
                var header = FindHeader(right);
                formsName = native.HeaderCell.AccessibilityObject.Name;
                wpfName = header == null ? null : UIElementAutomationPeer.CreatePeerForElement(header)?.GetName();
                formsValue = left[native.Index, 0].Value?.ToString();
                wpfValue = (managed.GetCellContent(right.Items[0]) as System.Windows.Controls.TextBlock)?.Text;
                if (header is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } &&
                    changes == count && view.SortPriority(price) == priority && formsName == expected && wpfName == expected &&
                    formsValue == first.ToString(CultureInfo.InvariantCulture) && wpfValue == formsValue)
                {
                    Assert(left.RowCount == 50 && right.Items.Count == 50 && view.Rows()[0].Key == first &&
                        edits == 0 && !session.HasChanges && ReferenceEquals(session.Original, original),
                        $"Header change {count} must affect only the projected rows, edits {edits}");
                    if (priority != 0)
                    {
                        string marker = expected[..expected.LastIndexOf(' ')];
                        var font = native.HeaderCell.InheritedStyle.Font;
                        var size = TextRenderer.MeasureText(marker, font);
                        var text = new FormattedText(marker, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                            new Typeface(header.FontFamily, header.FontStyle, header.FontWeight, header.FontStretch),
                            header.FontSize, header.Foreground, VisualTreeHelper.GetDpi(header).PixelsPerDip);
                        Assert(size.Width <= native.Width && size.Height <= left.ColumnHeadersHeight &&
                            text.Width <= header.ActualWidth && text.Height <= header.ActualHeight + 1,
                            $"Header too small for '{marker}': WinForms {size} in {native.Width}×{left.ColumnHeadersHeight}, " +
                            $"WPF {text.Width}×{text.Height} in {header.ActualWidth}×{header.ActualHeight}");
                    }
                    return header;
                }
                Thread.Sleep(15);
            } while (timer.Elapsed < TimeSpan.FromSeconds(4));
            throw new InvalidOperationException($"Expected '{expected}' and {first}, got '{formsName}' {formsValue} / " +
                $"'{wpfName}' {wpfValue}, changes {changes}, priority {view.SortPriority(price)}");
        }

        Check(0, 10000, 0, "Price");
        left.Enabled = false;
        var action = native.HeaderCell.AccessibilityObject;
        Assert(string.IsNullOrEmpty(action.DefaultAction), "Disabled grid must not offer sorting");
        action.DoDefaultAction();
        left.Enabled = true;
        Check(0, 10000, 0, "Price");
        Assert(action.DefaultAction == "Ascending", $"Unexpected sort action '{action.DefaultAction}'");
        var rect = left.GetCellDisplayRectangle(native.Index, -1, true);
        var point = left.PointToScreen(new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2));
        Assert(rect.Width > 0 && rect.Height > 0 && area.Contains(point) && left.RectangleToScreen(left.ClientRectangle).Contains(point),
            $"WinForms Price header outside the visible grid at {point}");
        activate(point);
        var target = Check(1, 9951, 1, "Price ↑1 Ascending");
        var center = target.PointToScreen(new(target.ActualWidth / 2, target.ActualHeight / 2));
        point = new Point((int)Math.Round(center.X), (int)Math.Round(center.Y));
        Assert(area.Contains(point) && bridge.RectangleToScreen(bridge.ClientRectangle).Contains(point),
            $"WPF Price header outside the visible grid at {point}");
        activate(point);
        Check(2, 10000, -1, "Price ↓1 Descending");
        Console.WriteLine($"Windows Price header input: 10000 -> 9951 -> 10000, two changes, two accessible names, no edit, " +
            $"high contrast {SystemInformation.HighContrast}, text {(enlarged ? 150 : 100)}%");
    }
}
