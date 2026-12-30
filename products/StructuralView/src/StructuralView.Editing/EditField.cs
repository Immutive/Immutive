namespace Immutive.StructuralView.Editing;

/// <summary>A typed value in the draft with separate storage for unconverted text.</summary>
public sealed class EditField<T>
{
    private readonly Cursor cursor;
    private readonly int index;
    private readonly string id;
    private IEqualityComparer<T>? comparer;

    internal EditField(Cursor cursor, int index, string id, T original)
    {
        this.cursor = cursor;
        this.index = index;
        this.id = id;
        OriginalValue = original;
    }

    /// <summary>Schema field identifier for this placement.</summary>
    public string Id => cursor.Describe(index, id)?.Id ?? throw new InvalidOperationException("Excluded field.");
    /// <summary>Typed value before draft edits.</summary>
    public T OriginalValue { get; }
    /// <summary>Latest successfully converted value, or the original value if unchanged.</summary>
    public T Value => Read(cursor.Find());

    private T Read(Node? node) => node?.Values is { } map && map.TryGetValue(index, out var value)
        ? (T)value! : OriginalValue;

    /// <summary>Read the current typed input, including the original or an accepted null. Returns false with default on conversion failure. Domain rules are separate.</summary>
    public bool TryGetInputValue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        var node = cursor.Find();
        if (node?.Invalid?.ContainsKey(index) == true)
        {
            value = default;
            return false;
        }
        value = Read(node);
        return true;
    }

    /// <summary>Whether the draft holds a replacement value.</summary>
    public bool IsChanged => cursor.Find()?.Values?.ContainsKey(index) == true;
    /// <summary>Text that could not be converted, or null.</summary>
    public string? InvalidText => Invalid?.Text;
    /// <summary>Source unit of the unconverted text, or null for ordinary input.</summary>
    public string? InvalidUnit => Invalid?.Unit;
    /// <summary>Conversion failure, independent of validation of the stored value.</summary>
    public EditInputError? InputError => Invalid?.Error;
    internal InvalidInput? Invalid => cursor.Find()?.Invalid?.GetValueOrDefault(index);
    internal Draft Owner => cursor.Draft;

    internal string Address => cursor.Address(index);
    internal string DiagnosticAddress => cursor.DiagnosticAddress(index);

    /// <summary>Bind to a view. Omitting the parser limits the cell to reading.</summary>
    public EditCell Bind(Func<EditAccess> access, Func<T, string> format,
        Func<string, (bool Success, T Value)>? parse = null) =>
        new(access, new EditCell.Custom<T>(this, format, parse), typeof(T) == typeof(string));

    /// <summary>Create a diagnostic addressed to this field in its current row.</summary>
    public EditProblem Problem(string message, bool warning = false)
    {
        _ = cursor.Find(); // Reject stale row and generation before attaching a diagnostic.
        return new(Address, message, warning);
    }

    /// <summary>Replace the draft value. A value equal to the original under the schema comparer reverts the edit.</summary>
    public void Set(T value)
    {
        var (path, field) = cursor.CheckField(id);
        // Reading a column does not need a comparison rule. Reuse the path checked for writing.
        comparer ??= cursor.Draft.Context.EditComparer<T>(path);
        if (comparer.Equals(OriginalValue, value)) { Revert(); return; }
        var node = cursor.Ensure();
        if (node.Values?.TryGetValue(index, out var previous) == true && comparer.Equals((T)previous!, value))
        {
            // Repair the text without replacing the equivalent typed value.
            if (node.Invalid?.Remove(index) == true) cursor.Draft.Publish();
            return;
        }
        node.Invalid?.Remove(index);
        (node.Values ??= new())[index] = value;
        cursor.Draft.Publish(field);
    }

    // A failed conversion preserves the previous typed value for dependent views.
    /// <summary>Parse text and return success. On failure, preserve the last typed value.</summary>
    public bool SetInput(string text, Func<string, (bool Success, T Value)> parse)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(parse);
        cursor.CheckField(id);
        var (success, value) = parse(text);
        if (success) Set(value);
        else Reject(new(text, null, EditInputError.Format));
        return success;
    }

    internal void Reject(InvalidInput input)
    {
        cursor.CheckField(id);
        if (Invalid == input) return;
        (cursor.Ensure().Invalid ??= new())[index] = input;
        cursor.Draft.Publish();
    }

    /// <summary>Remove both the typed change and any invalid input for this field.</summary>
    public void Revert()
    {
        var field = cursor.CheckField(id).Field;
        var node = cursor.Find();
        if (node is null) return;
        bool changed = node.Values?.Remove(index) == true;
        if (node.Invalid?.Remove(index) == true || changed)
        {
            cursor.Prune();
            cursor.Draft.Publish(field);
        }
    }
}
