using System.Globalization;
using System.Windows.Automation;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsEditor = Immutive.StructuralView.WinForms.StructureEditor;
using WpfEditor = Immutive.StructuralView.Wpf.StructureEditor;

internal static partial class Program
{
    // Use the Windows client API, including the HWND bridge, on its own MTA thread.
    // UI スレッドを止めず、Windows の支援技術から取得できる名前・値・診断を確認する。
    private static void CheckAutomationClient()
    {
        var order = new Shipment(new(1, 3), [new(7, 5m, 2)], 0m, null);
        var session = Shipment.StructureSchema.BeginEdit(order);
        using var left = FormsEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var right = WpfEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var host = new Form { ClientSize = new Size(1100, 620), ShowInTaskbar = false };
        var bridge = new ElementHost { Dock = DockStyle.Right, Width = 550, Child = right };
        left.Dock = DockStyle.Fill;
        host.Controls.Add(left);
        host.Controls.Add(bridge);

        Exception? failure = null;
        host.Shown += async (_, _) =>
        {
            try
            {
                var formsHandle = left.Handle;
                var wpfHandle = ((System.Windows.Interop.HwndSource)
                    System.Windows.PresentationSource.FromVisual(right)).Handle;
                await Task.Run(() => ExerciseProviders(formsHandle, wpfHandle)).WaitAsync(TimeSpan.FromSeconds(15));
            }
            catch (Exception ex) { failure = ex; }
            finally { host.Close(); }
        };
        host.ShowDialog();
        if (failure != null) throw new InvalidOperationException("Windows UI Automation client failed.", failure);
        Assert(!session.HasInvalidInput && session.Fields.Parcels.ByKey(7).Price.Value == 9m &&
            order.Parcels[0].Price == 5m, "UI Automation corrects the same draft without writing the original");
        Console.WriteLine("Windows UI Automation: Price name, edit role, keyboard access, invalid input and correction");
    }

    private static void ExerciseProviders(IntPtr formsHandle, IntPtr wpfHandle)
    {
        static (AutomationElement Field, ValuePattern Value) Price(IntPtr handle, string source)
        {
            var root = AutomationElement.FromHandle(handle);
            var fields = root.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.NameProperty, "Price"),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)));
            Assert(fields.Count == 1, $"{source}: found {fields.Count} Price edits");
            var field = fields[0];
            Assert(field.Current.IsKeyboardFocusable && field.Current.IsEnabled, $"{source}: Price is reachable");
            return (field, (ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern));
        }
        var forms = Price(formsHandle, "WinForms");
        var wpf = Price(wpfHandle, "WPF");
        Assert(forms.Value.Current.Value == "5" && wpf.Value.Current.Value == "5", "Initial price in both editors");
        forms.Value.SetValue("1e-");
        Assert(wpf.Value.Current.Value == "1e-" && wpf.Field.Current.HelpText.Contains("Invalid input"),
            $"WPF value '{wpf.Value.Current.Value}', help '{wpf.Field.Current.HelpText}'");
        wpf.Value.SetValue("9");
        Assert(forms.Value.Current.Value == "9" && string.IsNullOrEmpty(wpf.Field.Current.HelpText),
            $"Corrected WinForms value '{forms.Value.Current.Value}', WPF help '{wpf.Field.Current.HelpText}'");
    }
}
