using System.Globalization;
using System.Windows.Automation;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsEditor = Immutive.StructuralView.WinForms.StructureEditor;
using WpfEditor = Immutive.StructuralView.Wpf.StructureEditor;
using Label = System.Windows.Forms.Label;
using W = System.Windows.Controls;
using X = System.Windows;

internal static partial class Program
{
    // The parent enables a Windows contrast theme before starting this process.
    // 起動前に有効になった OS の配色を使う。アプリ側のテーマは指定しない。
    private static void CheckSystemContrast()
    {
        Assert(SystemInformation.HighContrast && X.SystemParameters.HighContrast,
            $"Expected Windows high contrast, WinForms={SystemInformation.HighContrast}, WPF={X.SystemParameters.HighContrast}");
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 3), [new(7, 5m, 2)], 0m, null));
        var price = session.Fields.Parcels.ByKey(7).Price;
        using var form = FormsEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var view = WpfEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var large = new Font(form.Font.FontFamily, form.Font.SizeInPoints * 1.5f);
        using var host = new Form { ClientSize = new Size(800, 660), ShowInTaskbar = false };
        var bridge = new ElementHost { Dock = DockStyle.Bottom, Height = 330, Child = view };
        form.Dock = DockStyle.Fill;
        host.Controls.Add(form);
        host.Controls.Add(bridge);
        host.Show();
        host.Activate();

        var panel = (FlowLayoutPanel)form.Controls[0];
        var stack = (W.StackPanel)((W.ScrollViewer)view.Content).Content;
        var input = panel.Controls.OfType<FlowLayoutPanel>().SelectMany(row => row.Controls.OfType<TextBox>())
            .Single(b => b.AccessibleName == "Price");
        var field = stack.Children.OfType<W.StackPanel>().SelectMany(row => row.Children.OfType<W.TextBox>())
            .Single(b => AutomationProperties.GetName(b) == "Price");
        var native = input.Parent!.Controls.OfType<Label>().ToArray();
        var managed = ((W.StackPanel)field.Parent).Children.OfType<W.TextBlock>().ToArray();
        var regularSize = field.FontSize;
        var normal = native[0].BackColor;
        Console.WriteLine($"WinForms control {SystemColors.Control.ToArgb():X8}/{SystemColors.ControlText.ToArgb():X8}, " +
            $"window {SystemColors.Window.ToArgb():X8}/{SystemColors.WindowText.ToArgb():X8}, " +
            $"bridge {bridge.BackColor.ToArgb():X8}/{bridge.ForeColor.ToArgb():X8}, " +
            $"WPF control {X.SystemColors.ControlBrush}/{X.SystemColors.ControlTextBrush}, " +
            $"editor {view.Background}/{view.Foreground}, input {field.Background}/{field.Foreground}, " +
            $"label {managed[0].Background}/{managed[0].Foreground}");

        void Check(bool invalid)
        {
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, X.Threading.DispatcherPriority.ApplicationIdle);
            string expected = invalid ? "1e-" : "9";
            string message = invalid ? "Invalid input" : "";
            Assert(input.Text == expected && field.Text == expected && session.HasInvalidInput == invalid &&
                price.Value == (invalid ? 5m : 9m) && session.Original.Parcels[0].Price == 5m,
                "Both controls must preserve the price and the original under high contrast");
            Assert((input.AccessibilityObject.Description ?? "") == message && AutomationProperties.GetHelpText(field) == message &&
                native[0].Text == managed[0].Text && native[0].Text.Contains('!') == invalid &&
                native[1].Text == managed[1].Text && native[1].Text.Contains("Invalid input") == invalid,
                "Show and clear visible and accessible diagnostics without relying on colour");
            Assert(native[0].BackColor == normal && managed[0].Background == null,
                "State highlights must not override Windows high contrast");
            CheckPair(input.ForeColor, input.BackColor, "WinForms price");
            CheckPair(Opaque(field.Foreground), Opaque(field.Background), "WPF price");
            foreach (var text in native)
                CheckPair(text.ForeColor, text.BackColor, "WinForms caption or diagnostic");
            foreach (var text in managed)
                CheckPair(Opaque(text.Foreground), (text.Background ?? view.Background) is { } brush
                    ? Opaque(brush) : bridge.BackColor, "WPF caption or diagnostic");
            Assert(native.All(l => l.GetPreferredSize(new(l.Width, 0)).Height <= l.Height && !l.AutoEllipsis) &&
                managed.All(l => l.ActualHeight + 1 >= l.DesiredSize.Height &&
                    l.ActualWidth + l.Margin.Left + l.Margin.Right + 1 >= l.DesiredSize.Width) &&
                input.Height >= input.Font.Height && field.ActualHeight >= field.FontSize,
                "Price, state marker and diagnostic must fit at the current font size");
        }

        input.Focus();
        input.Text = "1e-";
        Check(true);
        Assert(input.Focused && input.Visible, "WinForms focus on invalid price");
        form.Font = large;
        view.FontSize = regularSize * 1.5;
        Check(true);
        Assert(input.Font.SizeInPoints == large.SizeInPoints && field.FontSize == regularSize * 1.5,
            "Text size must increase independently of monitor DPI");
        Assert(host.ContainsFocus && input.Focused, "Focus must survive text enlargement");
        SendKeys.SendWait("{TAB}");
        Application.DoEvents();
        Assert(host.ContainsFocus && !input.Focused, "Tab must leave the invalid Price field");
        SendKeys.SendWait("+{TAB}");
        Application.DoEvents();
        Assert(input.Focused && input.AccessibilityObject.State.HasFlag(AccessibleStates.Focused),
            "Shift+Tab must return focus to Price");
        Check(true);
        bridge.Focus();
        field.BringIntoView();
        field.Focus();
        field.Text = "9";
        Check(false);
        Assert(field.IsKeyboardFocused && field.IsVisible, "WPF focus on corrected price");
        var dpi = X.Media.VisualTreeHelper.GetDpi(field);
        Console.WriteLine($"Windows high contrast enabled in both UIs, contrast >= 4.5, text 100% and 150%, " +
            $"price correction, Tab and Shift+Tab, WinForms DPI {input.DeviceDpi}, WPF scale {dpi.DpiScaleX}");
    }
}
