using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Forms.Integration;
using EditingDomain;
using Immutive.StructuralView.Editing;
using FormsEditor = Immutive.StructuralView.WinForms.StructureEditor;
using Input = System.Windows.Input;
using Label = System.Windows.Forms.Label;
using WpfEditor = Immutive.StructuralView.Wpf.StructureEditor;
using W = System.Windows.Controls;
using Media = System.Windows.Media;

internal static partial class Program
{
    // Real controls on the runner's desktop. A host palette and a larger font do
    // not change Windows' contrast theme, monitor DPI or Narrator configuration.
    // 実際の入力欄を使い、OS の設定は変更せずホストの配色と文字サイズを検査する。
    private static void CheckVisualAccess()
    {
        var session = Shipment.StructureSchema.BeginEdit(new Shipment(new(1, 3), [new(7, 5m, 2)], 0m, null));
        var price = session.Fields.Parcels.ByKey(7).Price;
        var mode = EditMode.Editable;
        EditAccess Policy(EditMember m) => new(m.Id == price.Id ? mode : EditMode.Editable);
        session.ValidateWith(_ => price.Value > 10 ? [price.Problem("Review price", warning: true)] : []);
        using var form = FormsEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        using var view = WpfEditor.Create(session, Policy, CultureInfo.InvariantCulture);
        using var picker = ThemePicker([], [], form, view);
        using var enlarged = new Font(form.Font.FontFamily, form.Font.SizeInPoints * 2);
        using var host = new Form { ClientSize = new Size(1080, 510), ShowInTaskbar = false };
        var bridge = new ElementHost { Dock = DockStyle.Right, Width = 540, Child = view };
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
        var caption = input.Parent!.Controls.OfType<Label>().First();
        var label = ((W.StackPanel)field.Parent).Children.OfType<W.TextBlock>().First();
        var peer = UIElementAutomationPeer.CreatePeerForElement(field)!;
        void Layout()
        {
            host.PerformLayout();
            form.PerformLayout();
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        void Diagnostics(string text)
        {
            Layout();
            string description = input.AccessibilityObject.Description ?? "";
            string help = peer.GetHelpText() ?? "";
            Assert(input.AccessibilityObject.Name == "Price" && peer.GetName() == "Price" &&
                description == text && help == text, $"Price diagnostics: '{description}', '{help}', expected '{text}'");
        }
        void Contrast()
        {
            Layout();
            CheckPair(input.ForeColor, input.BackColor, "WinForms input");
            CheckPair(caption.ForeColor, caption.BackColor, "WinForms label");
            CheckPair(Opaque(field.Foreground), Opaque(field.Background), "WPF input");
            CheckPair(Opaque(label.Foreground), Opaque(label.Background ?? view.Background), "WPF label");
        }

        price.Set(12m);
        var warning = session.Problems.Single();
        Diagnostics("Review price");
        var dpi = Media.VisualTreeHelper.GetDpi(field);
        Assert(Math.Abs(dpi.PixelsPerInchX - input.DeviceDpi) < 1 &&
            Math.Abs(dpi.PixelsPerInchY - input.DeviceDpi) < 1, "Hosted controls must agree on monitor DPI");
        form.Enabled = false;
        view.IsEnabled = false;
        Assert(!form.TryReveal(warning) && !view.TryReveal(warning), "Disabled hosts must allow a fallback target");
        form.Enabled = true;
        view.IsEnabled = true;
        Assert(form.TryReveal(warning) && input.Focused, "WinForms must focus the nested diagnostic");
        picker.SelectedIndex = 1;
        Contrast();
        Assert(input.Focused && input.Visible, "WinForms focus survives a palette change");
        bridge.Focus();
        Assert(view.TryReveal(warning), "Reveal WPF warning");
        Layout();
        Assert(field.IsKeyboardFocused && peer.HasKeyboardFocus(), "WPF must focus the nested diagnostic");
        picker.SelectedIndex = 2;
        Contrast();
        Assert(field.IsKeyboardFocused && field.IsVisible, "WPF focus survives a palette change");

        field.Text = "1e-";
        Diagnostics("Invalid input · Review price");
        form.Font = enlarged;
        double enlargedSize = view.FontSize * 2;
        view.FontSize = enlargedSize;
        foreach (int choice in new[] { 0, 1, 2 })
        {
            picker.SelectedIndex = choice;
            Contrast();
            Assert(input.Text == "1e-" && field.Text == input.Text && price.Value == 12m &&
                caption.Text == label.Text && label.Text.Contains('!') && label.Text.Contains('⚠'),
                "Both diagnostic markers and the draft must survive a palette change");
        }

        Assert(input.Font.SizeInPoints == enlarged.SizeInPoints && caption.Font.SizeInPoints == enlarged.SizeInPoints &&
            field.FontSize == enlargedSize && label.FontSize == enlargedSize, "Price inputs and labels inherit enlarged text");
        Assert(caption.Height >= caption.Font.Height &&
            caption.GetPreferredSize(new(caption.Width, 0)).Height <= caption.Height && !caption.AutoEllipsis &&
            label.ActualHeight >= label.FontSize && label.ActualHeight + 1 >= label.DesiredSize.Height &&
            label.TextWrapping == System.Windows.TextWrapping.Wrap, "Expanded price labels must fit without ellipsis");

        // Start at the end of the long diagnostic. Focusing the input alone can leave its label off screen.
        // 長い診断の末尾から戻ったときも、項目名と入力を同時に見分けられることを確認する。
        panel.AutoScrollPosition = new Point(panel.DisplayRectangle.Width, 0);
        var scroll = (W.ScrollViewer)view.Content;
        scroll.ScrollToRightEnd();
        Layout();
        Assert(form.TryReveal(warning) && input.Focused, "Reveal an enlarged WinForms price");
        Layout();
        var viewport = panel.RectangleToScreen(panel.ClientRectangle);
        Assert(viewport.Contains(caption.RectangleToScreen(caption.ClientRectangle)) &&
            viewport.Contains(input.RectangleToScreen(input.ClientRectangle)),
            $"WinForms viewport {viewport}, label {caption.RectangleToScreen(caption.ClientRectangle)}, " +
            $"input {input.RectangleToScreen(input.ClientRectangle)}, scroll {panel.AutoScrollPosition}, DPI {input.DeviceDpi}");
        bridge.Focus();
        Assert(view.TryReveal(warning), "Reveal an enlarged WPF price");
        Layout();
        var visible = new System.Windows.Rect(-1, -1, scroll.ActualWidth + 2, scroll.ActualHeight + 2);
        System.Windows.Rect Bounds(System.Windows.FrameworkElement element) =>
            element.TransformToAncestor(scroll).TransformBounds(new System.Windows.Rect(element.RenderSize));
        Assert(field.IsKeyboardFocused && visible.Contains(Bounds(label)) && visible.Contains(Bounds(field)),
            $"WPF viewport {visible}, label {Bounds(label)}, input {Bounds(field)}, focused={field.IsKeyboardFocused}, " +
            $"scroll {scroll.HorizontalOffset}/{scroll.VerticalOffset}, DPI {dpi.PixelsPerInchX}");

        // Traverse the WPF tab order without sending keys to the foreground application.
        // 前面のアプリにキーを送らず、WPF のタブ順で誤入力のある欄を往復する。
        Assert(field.MoveFocus(new(Input.FocusNavigationDirection.Next)), "Leave the invalid WPF price");
        Layout();
        Assert(!field.IsKeyboardFocused && Input.Keyboard.FocusedElement is System.Windows.UIElement next &&
            next.MoveFocus(new(Input.FocusNavigationDirection.Previous)), "Navigate back to Price");
        Diagnostics("Invalid input · Review price");
        Assert(field.IsKeyboardFocused && peer.HasKeyboardFocus() && session.HasInvalidInput &&
            input.Text == "1e-" && field.Text == input.Text && price.Value == 12m,
            "Returning focus must preserve the invalid draft and the last valid price");

        // A local two-colour host removes state-specific backgrounds.
        form.StateColors = default;
        form.ForeColor = Color.Yellow;
        form.BackColor = Color.Black;
        view.Foreground = Media.Brushes.Yellow;
        view.Background = Media.Brushes.Black;
        foreach (var state in new[] { "Changed", "Warning", "Error" })
            view.Resources[$"StructuralView.{state}Background"] = Media.Brushes.Black;
        var inputStyle = new System.Windows.Style(typeof(W.TextBox));
        inputStyle.Setters.Add(new System.Windows.Setter(W.Control.ForegroundProperty, view.Foreground));
        inputStyle.Setters.Add(new System.Windows.Setter(W.Control.BackgroundProperty, view.Background));
        view.Resources[typeof(W.TextBox)] = inputStyle;
        Contrast();
        Diagnostics("Invalid input · Review price");
        Assert(caption.BackColor == Color.Black && SameColor(label.Background, Media.Brushes.Black) &&
            caption.Text.Contains('!') && label.Text.Contains('⚠'), "State remains available without state colors");
        field.Text = "9";
        Diagnostics("");
        Contrast();
        Assert(!session.HasInvalidInput && price.Value == 9m && field.Text == "9" && input.Text == field.Text &&
            caption.Text == label.Text && !caption.Text.Contains('!') && !caption.Text.Contains('⚠') &&
            !form.TryReveal(warning) && !view.TryReveal(warning), "Both editors clear the error and warning after correction");
        price.Set(12m);
        mode = EditMode.Disabled;
        session.Refresh();
        var blocked = session.Problems.Single();
        Assert(!input.Enabled && !peer.IsEnabled() && !form.TryReveal(blocked) && !view.TryReveal(blocked),
            "Disabled controls cannot be targeted through diagnostics");
        mode = EditMode.Editable;
        session.Refresh();
        session.Revert();
        Diagnostics("");
        Assert(caption.Text == "Price" && label.Text == "Price" && input.Enabled && peer.IsEnabled() &&
            input.Text == "5" && field.Text == "5", "Restore clears the diagnostic and the change marker");
        Console.WriteLine($"Windows visual access: contrast >= 4.5, 200% text, focus, diagnostic lifetime, WinForms DPI {input.DeviceDpi}, WPF scale {dpi.DpiScaleX}");
    }
}
