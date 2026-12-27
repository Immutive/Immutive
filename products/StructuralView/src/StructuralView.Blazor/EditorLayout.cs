using Immutive.StructuralView.Editing;
using Microsoft.AspNetCore.Components;

namespace Immutive.StructuralView.Blazor;

/// <summary>Persist a candidate and return the accepted snapshot, or null to keep the draft.</summary>
public delegate Task<T?> CommitEdit<T>(T value, CancellationToken token) where T : class;

/// <summary>Override grouping, order, text and input template for a field.</summary>
public sealed record FieldStyle(string? Tab = null, string? Group = null, int Order = 0,
    string? Label = null, string? Hint = null, string? Placeholder = null,
    RenderFragment<EditorInput>? Template = null)
{
    /// <summary>HTML inputmode for the standard text input, such as numeric or decimal.</summary>
    public string? InputMode { get; init; }

    /// <summary>Optional text derived from the current converted draft value. Evaluated only for standard controls that allow editing and copying and have no conversion failure.</summary>
    public Func<object?, string?>? Supplement { get; init; }
}

/// <summary>Presentation is keyed by schema placement. Row identity is provided separately.</summary>
public sealed class EditorLayout<T> where T : class
{
    /// <summary>Rows per table page. Zero (default) keeps all rows on one page.</summary>
    public int PageSize { get; init; }
    /// <summary>Alternative ordering or filtering for tables.</summary>
    public IReadOnlyList<EditRowView> RowViews { get; init; } = [];
    /// <summary>Allow moving, resizing and hiding input columns in tables with a row view.</summary>
    public bool AllowColumnLayout { get; init; } = true;
    /// <summary>Nested groups represented by summary cells.</summary>
    public IReadOnlyList<EditGroupColumn<T>> GroupColumns { get; init; } = [];
    /// <summary>Number of field columns in the form.</summary>
    public int Columns { get; init; } = 1;
    /// <summary>Whether to organize the form into tabs. Without tabs, child tables open inside their parent cells.</summary>
    public bool Tabs { get; init; } = true;
    /// <summary>Whether to flatten nested groups.</summary>
    public bool Flatten { get; init; }
    /// <summary>CSS class for changed fields.</summary>
    public string ChangedClass { get; init; } = "sv-changed";
    /// <summary>Text marking a changed label.</summary>
    public string ChangedMark { get; init; } = "✎";
    /// <summary>Resolve member permissions for the current view.</summary>
    public Func<EditMember, EditAccess>? Access { get; init; }
    /// <summary>Override the resolved label for a member.</summary>
    public Func<EditMember, string, string>? Translate { get; init; }
    /// <summary>Supply a view-specific diagnostic for a member.</summary>
    public Func<EditMember, string?>? Error { get; init; }
    /// <summary>Decide whether a row appears in this view.</summary>
    public Func<EditMember, string, bool>? ShowRow { get; init; }
    internal List<(StructureSelection<T> Selection, FieldStyle Style)> Styles { get; } = [];
    /// <summary>Typed conversions shared with headless and desktop views of the same schema.</summary>
    public EditConversions Conversions { get; init; } = new();

    /// <summary>Apply a style to a selected placement and return this layout.</summary>
    public EditorLayout<T> Field(StructureSelection<T> selection, FieldStyle style)
    {
        Styles.Add((selection, style));
        return this;
    }
}

/// <summary>Templates receive guarded input operations, without exposing the draft or a raw setter.</summary>
public sealed class EditorInput
{
    internal InputBinding Binding { get; }
    internal EditorInput(InputBinding binding) => Binding = binding;
    /// <summary>Bind the input element so the editor can focus it.</summary>
    public ElementReference Element
    {
        get => Binding.Elements.GetValueOrDefault(Id);
        set => Binding.Elements[Id] = value;
    }
    /// <summary>Element identifier for the template input.</summary>
    public string Id => Binding.Id;
    /// <summary>Display label for this input.</summary>
    public string Label => Binding.Label;
    /// <summary>Current interaction permissions.</summary>
    public EditAccess Access => Binding.Cell.Access;
    /// <summary>Visible formatted value or unconverted input.</summary>
    public string? Text => Binding.Cell.Text;
    /// <summary>Whether this input has a conversion or validation error.</summary>
    public bool Invalid => Binding.Cell.IsInvalid || Binding.Error != null;
    /// <summary>Submit text to the guarded cell and return conversion success.</summary>
    public bool Input(string text) => Binding.Cell.Input(text);
}

internal sealed record InputBinding(Dictionary<string, ElementReference> Elements, string Id, string Label, EditCell Cell, string? Error);
