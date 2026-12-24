using System.Globalization;
using System.Windows.Automation;
using System.Windows.Forms.Integration;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using EditingDomain;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.WinForms;
using FormsEditor = Immutive.StructuralView.WinForms.StructureEditor;
using FormsGrid = Immutive.StructuralView.WinForms.StructureGrid;
using WpfEditor = Immutive.StructuralView.Wpf.StructureEditor;
using WpfGrid = Immutive.StructuralView.Wpf.StructureGrid;
using B = System.Windows.Media.Brushes;
using W = System.Windows.Controls;
using X = System.Windows;

internal static partial class Program
{
    private static void MonitorDisplay(Form window, W.Control wpf, string title)
    {
        void DisplaySettings()
        {
            var scale = VisualTreeHelper.GetDpi(wpf);
            window.Text = $"{title} — WinForms {window.DeviceDpi} DPI / WPF {scale.DpiScaleX:P0} " +
                $"· Windows high contrast: {SystemInformation.HighContrast}";
        }
        window.Shown += (_, _) => DisplaySettings();
        window.DpiChanged += (_, _) => window.BeginInvoke(DisplaySettings);
        window.SystemColorsChanged += (_, _) => DisplaySettings();
    }

    private static CheckBox TextScale(Font large, Control forms, W.Control wpf, FormsGrid[] native, WpfGrid[] managed)
    {
        var scale = new CheckBox { Text = "Text 150%", AutoSize = true };
        var regular = forms.Font;
        double size = wpf.FontSize;
        scale.CheckedChanged += (_, _) =>
        {
            forms.Font = scale.Checked ? large : regular;
            wpf.FontSize = scale.Checked ? size * 1.5 : size;
            foreach (var grid in native)
            {
                grid.Font = forms.Font;
                grid.AutoSizeRowsMode = scale.Checked ? DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders
                    : DataGridViewAutoSizeRowsMode.None;
            }
            foreach (var grid in managed) grid.FontSize = wpf.FontSize;
        };
        return scale;
    }

    private static ComboBox ThemePicker(FormsGrid[] native, WpfGrid[] managed, FormsEditor? forms = null, WpfEditor? wpf = null)
    {
        var picker = new ComboBox { AccessibleName = "Editor theme", DropDownStyle = ComboBoxStyle.DropDownList };
        picker.Items.AddRange(["System", "Dark", "Custom"]);
        picker.SelectedIndex = 0;
        picker.SelectedIndexChanged += (_, _) =>
        {
            bool dark = picker.SelectedIndex == 1, custom = picker.SelectedIndex == 2;
            var colors = dark ? new EditorColors(Color.DarkSlateBlue, Color.SaddleBrown, Color.Maroon)
                : custom ? new EditorColors(Color.PaleTurquoise, Color.Khaki, Color.LightPink)
                : new EditorColors(Color.LemonChiffon, Color.PeachPuff, Color.MistyRose);
            var background = dark ? Color.FromArgb(35, 39, 51) : custom ? Color.AliceBlue : SystemColors.Control;
            if (forms != null)
            {
                forms.StateColors = colors;
                forms.ForeColor = dark ? Color.White : SystemColors.ControlText;
                forms.BackColor = background;
            }
            foreach (var grid in native)
            {
                grid.DefaultCellStyle.ForeColor = dark ? Color.White : SystemColors.WindowText;
                grid.DefaultCellStyle.BackColor = dark || custom ? background : SystemColors.Window;
                grid.BackgroundColor = dark || custom ? background : SystemColors.AppWorkspace;
                grid.StateColors = colors;
            }
            IEnumerable<W.Control> hosts = managed;
            foreach (var host in wpf == null ? hosts : hosts.Append(wpf))
            {
                host.Foreground = dark ? B.White : X.SystemColors.ControlTextBrush;
                host.Background = dark ? B.MidnightBlue : custom ? B.AliceBlue : X.SystemColors.WindowBrush;
                host.Resources["StructuralView.ChangedBackground"] = dark ? B.DarkSlateBlue : custom ? B.PaleTurquoise : B.LemonChiffon;
                host.Resources["StructuralView.WarningBackground"] = dark ? B.SaddleBrown : custom ? B.Khaki : B.PeachPuff;
                host.Resources["StructuralView.ErrorBackground"] = dark ? B.Maroon : custom ? B.LightPink : B.MistyRose;
                var input = new X.Style(typeof(W.TextBox));
                input.Setters.Add(new X.Setter(W.Control.BackgroundProperty, host.Background));
                input.Setters.Add(new X.Setter(W.Control.ForegroundProperty, host.Foreground));
                host.Resources[typeof(W.TextBox)] = input;
                if (host is WpfGrid grid)
                {
                    grid.RowBackground = host.Background;
                    var style = CellTheme(host.Background);
                    style.Setters.Add(new X.Setter(W.Control.ForegroundProperty, host.Foreground));
                    grid.Resources[typeof(W.DataGridCell)] = style;
                }
            }
        };
        return picker;
    }

    private static X.Style CellTheme(System.Windows.Media.Brush background)
    {
        var style = new X.Style(typeof(W.DataGridCell));
        style.Setters.Add(new X.Setter(W.Control.BackgroundProperty, background));
        style.Triggers.Add(new X.Trigger
        {
            Property = W.DataGridCell.IsSelectedProperty, Value = true,
            Setters =
            {
                new X.Setter(W.Control.BackgroundProperty, new X.DynamicResourceExtension(X.SystemColors.HighlightBrushKey)),
                new X.Setter(W.Control.ForegroundProperty, new X.DynamicResourceExtension(X.SystemColors.HighlightTextBrushKey))
            }
        });
        return style;
    }

    private static bool SameColor(System.Windows.Media.Brush? actual, SolidColorBrush expected) =>
        actual is SolidColorBrush brush && brush.Color == expected.Color && brush.Opacity == expected.Opacity;

    private static void CheckAppearance()
    {
        var original = new Shipment(new(1, 3), [new(7, 5m, 2), new(8, 6m, 1)], 0m, null);
        var session = Shipment.StructureSchema.BeginEdit(original);
        session.EnableHistory(10);
        var parcels = Shipment.StructureFields.Parcels.Source;
        var price = session.Fields.Parcels.ByKey(7).Price;
        session.ValidateWith(_ => price.Value > 10 ? [price.Problem("Review price", warning: true)] : []);
        using var left = FormsGrid.Create(session, parcels, culture: CultureInfo.InvariantCulture);
        using var right = WpfGrid.Create(session, parcels, culture: CultureInfo.InvariantCulture);
        using var form = FormsEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var view = WpfEditor.Create(session, culture: CultureInfo.InvariantCulture);
        using var picker = ThemePicker([left], [right], form, view);
        using var large = new Font(form.Font.FontFamily, form.Font.SizeInPoints * 1.5f);
        using var scale = TextScale(large, form, view, [left], [right]);
        using var host = new Form { ClientSize = new Size(1080, 430), ShowInTaskbar = false };
        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1080, SplitterDistance = 540 };
        host.Controls.Add(split);
        form.Dock = DockStyle.Fill;
        left.Dock = DockStyle.Bottom;
        left.Height = 190;
        split.Panel1.Controls.Add(form);
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = view });
        split.Panel2.Controls.Add(new ElementHost { Dock = DockStyle.Bottom, Height = 190, Child = right });
        left.DefaultCellStyle.BackColor = Color.AliceBlue;
        left.Columns[1].DefaultCellStyle.BackColor = Color.Beige;
        left.Rows[1].DefaultCellStyle.BackColor = Color.Azure;
        var style = CellTheme(B.AliceBlue);
        var template = new W.ControlTemplate(typeof(W.DataGridCell))
        {
            VisualTree = new X.FrameworkElementFactory(typeof(W.ContentPresenter))
        };
        style.Setters.Add(new X.Setter(W.Control.TemplateProperty, template));
        right.CellStyle = style;
        host.Show();
        left.ClearSelection();
        right.ScrollIntoView(right.Items[0], right.Columns[1]);
        right.UpdateLayout();
        right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        right.SelectedCells.Clear();
        W.DataGridCell Cell()
        {
            var row = right.ItemContainerGenerator.ContainerFromIndex(0) ??
                throw new InvalidOperationException("Missing first WPF row in the visible grid");
            return Find(row) ?? throw new InvalidOperationException("Missing WPF price cell in the visible row");

            W.DataGridCell? Find(X.DependencyObject parent)
            {
                if (parent is W.DataGridCell cell) return cell.Column == right.Columns[1] ? cell : null;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    if (Find(VisualTreeHelper.GetChild(parent, i)) is { } match) return match;
                return null;
            }
        }
        bool InheritsColors() => left[2, 0].InheritedStyle.BackColor == Color.AliceBlue &&
            left[1, 0].InheritedStyle.BackColor == Color.Beige && left[1, 1].InheritedStyle.BackColor == Color.Azure;
        bool InheritsTemplate() => Cell().Template == template && SameColor(Cell().Background, B.AliceBlue);
        Assert(InheritsColors() && !left[1, 0].HasStyle, "WinForms keeps row, column and host colors");
        Assert(InheritsTemplate(), "WPF column must compose the host CellStyle");

        // Reproduce the two overrides that used to hide host settings, then remove them.
        // 以前の固定色と単独の列スタイルがホスト設定を遮ることも同じ検査で確かめる。
        left[2, 0].Style.BackColor = SystemColors.Window;
        var composed = right.Columns[1].CellStyle;
        right.Columns[1].CellStyle = new X.Style(typeof(W.DataGridCell))
        {
            Setters = { new X.Setter(W.Control.BackgroundProperty, B.Transparent) }
        };
        right.UpdateLayout();
        Assert(!InheritsColors() && !InheritsTemplate(), "Detect fixed cell color and uncomposed column style");
        left[2, 0].Style = null;
        right.Columns[1].CellStyle = composed;
        right.UpdateLayout();
        Assert(InheritsColors() && InheritsTemplate(), "Restoring the host styles must restore both cells");
        var native = ((FlowLayoutPanel)form.Controls[0]).Controls.OfType<FlowLayoutPanel>()
            .SelectMany(row => row.Controls.OfType<TextBox>()).First(b => b.AccessibleName == "Price");
        var input = ((W.StackPanel)((W.ScrollViewer)view.Content).Content).Children.OfType<W.StackPanel>()
            .SelectMany(row => row.Children.OfType<W.TextBox>()).First(b => AutomationProperties.GetName(b) == "Price");
        Color rendered = default;
        left.CellPainting += (_, e) =>
        {
            if (e.ColumnIndex == 1 && e.RowIndex == 0) rendered = e.CellStyle!.BackColor;
        };
        void Background(Color expected, SolidColorBrush brush)
        {
            rendered = default;
            left.Refresh();
            right.UpdateLayout();
            right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert(rendered.ToArgb() == expected.ToArgb() && SameColor(Cell().Background, brush),
                $"State backgrounds: got {rendered} / {Cell().Background}, expected {expected} / {brush}");
        }
        // Both themes change live. Explicit column styling takes precedence for normal cells.
        // テーマ変更は入力や選択を確定しない。通常セルには列の色を優先する。
        picker.SelectedIndex = 1;
        right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert(native.ForeColor == Color.White && SameColor(input.Foreground, B.White) &&
            left.ContextMenuStrip!.ForeColor == Color.White && SameColor(right.ContextMenu!.Foreground, B.White),
            "Generated inputs and menus follow host colors");
        price.Set(9m);
        Background(Color.DarkSlateBlue, B.DarkSlateBlue);
        price.Set(12m);
        Background(Color.SaddleBrown, B.SaddleBrown);
        Assert(session.Undo() && price.Value == 9m, "Warning is cleared on undo");
        Background(Color.DarkSlateBlue, B.DarkSlateBlue);
        picker.SelectedIndex = 2;
        Assert(session.Redo() && price.Value == 12m, "A palette change does not clear redo history");
        Background(Color.Khaki, B.Khaki);
        picker.SelectedIndex = 1;
        native.Text = "1e-";
        Background(Color.Maroon, B.Maroon);
        Assert(left[1, 0].ToolTipText.Contains("Review price") && AutomationProperties.GetHelpText(Cell()).Contains("Invalid input"),
            "Simultaneous warning and input error remain available without color");
        Cell().IsSelected = true;
        picker.SelectedIndex = 2;
        right.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert(Cell().IsSelected && SameColor(Cell().Background, X.SystemColors.HighlightBrush) &&
            input.Text == "1e-" && native.Text == "1e-" && session.HasInvalidInput &&
            price.Value == 12m && original.Parcels[0].Price == 5m, "Theme change preserves selection, invalid input and draft");
        Cell().IsSelected = false;
        Background(Color.LightPink, B.LightPink);
        scale.Checked = true;
        view.UpdateLayout();
        right.UpdateLayout();
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(input);
        Assert(native.Font.SizeInPoints == large.SizeInPoints && input.FontSize == view.FontSize &&
            left[1, 0].InheritedStyle.Font!.SizeInPoints == large.SizeInPoints && Cell().FontSize == view.FontSize &&
            native.AccessibilityObject.Name == "Price" && peer?.GetName() == "Price" &&
            native.AccessibilityObject.Description?.Contains("Invalid input") == true &&
            peer.GetHelpText().Contains("Review price") && session.HasInvalidInput && input.Text == "1e-",
            "Larger text keeps the draft, control names and diagnostics for assistive technology");
        Console.WriteLine($"Desktop accessibility: text 150%, WinForms DPI {native.DeviceDpi}, WPF scale {VisualTreeHelper.GetDpi(input).DpiScaleX}");
        scale.Checked = false;
        session.Revert();
        Background(Color.Beige, B.AliceBlue);
        Assert(!session.HasChanges && !session.HasInvalidInput && !left[1, 0].HasStyle, "No residual cell state after cancellation");
        right.CellStyle = null;
        right.Resources[typeof(W.DataGridCell)] = CellTheme(B.Honeydew);
        Background(Color.Beige, B.Honeydew);
        Console.WriteLine("Desktop themes: input, style precedence, selection, diagnostics and cancellation");
    }
}
