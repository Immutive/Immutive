using System.Windows;
using AutomationProperties = System.Windows.Automation.AutomationProperties;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Immutive.StructuralView.Wpf;

// One style per column, never one per row. A missing DynamicResource falls back to
// dependency-property metadata, so an ancestor can supply or replace a brush later.
// 列ごとのスタイルで、親リソースの指定と差し替えを既定色より優先する。
internal static class EditorAppearance
{
    private static DependencyProperty BrushProperty(string name, Brush fallback) =>
        DependencyProperty.RegisterAttached(name, typeof(Brush), typeof(EditorAppearance), new PropertyMetadata(fallback));

    private static readonly DependencyProperty Changed = BrushProperty("ChangedBackground", Brushes.LemonChiffon);
    private static readonly DependencyProperty Warning = BrushProperty("WarningBackground", Brushes.PeachPuff);
    private static readonly DependencyProperty Error = BrushProperty("ErrorBackground", Brushes.MistyRose);

    internal static DependencyProperty? State(StructureEditor.Entry? item) =>
        item?.Error != null ? Error : item?.Warning != null ? Warning : item?.Original != null ? Changed : null;

    private static Binding BrushBinding(DependencyProperty property) =>
        new() { RelativeSource = RelativeSource.Self, Path = new PropertyPath(property) };

    internal static void Label(TextBlock label, StructureEditor.Entry item, ref DependencyProperty? previous)
    {
        var state = State(item);
        if (state != null && SystemParameters.HighContrast) state = null;
        if (previous == state) return;
        if (previous != null) label.ClearValue(previous);
        previous = state;
        if (state is { } property)
        {
            label.SetResourceReference(property, "StructuralView." + property.Name);
            label.SetBinding(TextBlock.BackgroundProperty, BrushBinding(property));
        }
        else label.ClearValue(TextBlock.BackgroundProperty);
    }

    internal static Style CellStyle(int index, Style? host)
    {
        var style = new Style(typeof(DataGridCell), host);
        var hint = new Binding($"[{index}].Hint");
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, hint));
        style.Setters.Add(new Setter(AutomationProperties.HelpTextProperty, hint));
        style.Setters.Add(new Setter(UIElement.IsEnabledProperty, new Binding($"[{index}].Enabled")));
        if (!SystemParameters.HighContrast)
        {
            var state = new Binding($"[{index}].State");
            var selected = new Binding(nameof(DataGridCell.IsSelected)) { RelativeSource = RelativeSource.Self };
            foreach (var property in new[] { Changed, Warning, Error })
                style.Triggers.Add(new MultiDataTrigger
                {
                    Conditions = { new Condition(selected, false), new Condition(state, property) },
                    Setters =
                    {
                        new Setter(property, new DynamicResourceExtension("StructuralView." + property.Name)),
                        new Setter(Control.BackgroundProperty, BrushBinding(property))
                    }
                });
        }
        return style;
    }
}

public sealed partial class StructureGrid
{
    private static readonly DependencyProperty ImplicitCellStyleProperty =
        DependencyProperty.Register("ImplicitCellStyle", typeof(Style), typeof(StructureGrid));

    private Style? HostCellStyle => CellStyle ?? (Style?)GetValue(ImplicitCellStyleProperty);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == CellStyleProperty || (e.Property == ImplicitCellStyleProperty && CellStyle == null))
            for (int i = 0; i < Columns.Count; i++)
                Columns[i].CellStyle = EditorAppearance.CellStyle(i, HostCellStyle);
    }

    // Popup and Window are outside the grid's visual tree. Share the resource dictionary,
    // not snapshots of its values, and bind typography across that boundary.
    // 別ツリーにも辞書そのものを共有し、実行中のリソース変更を反映する。
    private void ShareResources(Control target)
    {
        target.Resources.MergedDictionaries.Add(Resources);
        foreach (var property in new[] { FontFamilyProperty, FontSizeProperty, FontStyleProperty, FontWeightProperty, ForegroundProperty, BackgroundProperty })
            target.SetBinding(property, new Binding { Source = this, Path = new PropertyPath(property) });
    }

    private void ApplyMenuTheme(ContextMenu menu) => ShareResources(menu);
}
