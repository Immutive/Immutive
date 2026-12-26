namespace Immutive.StructuralView.Editing;

// Default-initialized access fails closed. Parent containers can only restrict their children.
/// <summary>Interaction permitted by a view.</summary>
public enum EditMode
{
    /// <summary>Do not display the value.</summary>
    Hidden,
    /// <summary>Show without focus or editing.</summary>
    Disabled,
    /// <summary>Allow focus but prohibit changes.</summary>
    ReadOnly,
    /// <summary>Allow input when a parser is available.</summary>
    Editable,
}

/// <summary>View permissions for one member. A default value hides the member.</summary>
public readonly record struct EditAccess(EditMode Mode, bool AllowCopy = true)
{
    /// <summary>Whether the view can display the value.</summary>
    public bool Visible => Mode is EditMode.Editable or EditMode.ReadOnly or EditMode.Disabled;
    /// <summary>Whether the view can move focus to this member.</summary>
    public bool Focusable => Mode is EditMode.Editable or EditMode.ReadOnly;
    /// <summary>Whether this member can contribute to a copied selection.</summary>
    public bool CanCopy => AllowCopy && Focusable;
    /// <summary>Whether this view permits input.</summary>
    public bool CanEdit => Mode == EditMode.Editable;
    /// <summary>Combine parent and child permissions, keeping the more restrictive policy.</summary>
    public EditAccess Restrict(EditAccess child) =>
        new(!Visible || !child.Visible ? EditMode.Hidden : (EditMode)Math.Min((int)Mode, (int)child.Mode),
            AllowCopy && child.AllowCopy);
}

/// <summary>Outcome of a rectangular paste.</summary>
public enum PasteResult
{
    /// <summary>Committed the entire rectangle to the draft.</summary>
    Applied,
    /// <summary>The source or target shape is unsuitable.</summary>
    Shape,
    /// <summary>At least one cell disallows editing.</summary>
    Denied,
    /// <summary>Conversion, construction or validation failed.</summary>
    Invalid,
    /// <summary>The selection no longer refers to the same draft.</summary>
    Stale,
}

// Short-lived binding to one specific row and generation, never a mutable display index.
/// <summary>A short-lived binding to a specific draft cell, including access and conversion policies.</summary>
public sealed class EditCell
{
    private readonly Func<EditAccess> access;
    private readonly IValue value;
    internal bool IsText { get; }
    internal string? Unit => value.Unit;
    internal Draft Owner => value.Owner;
    internal string Address => value.Address;

    // Keep one typed field binding per cell. Read live state and build the address only for paste.
    // セルごとに型付きの項目を一つ保持し、状態は都度読む。アドレスは貼り付け時だけ生成する。
    internal interface IValue
    {
        Draft Owner { get; }
        string Address { get; }
        bool Changed { get; }
        bool Invalid { get; }
        string? Unit { get; }
        string Display();
        bool CanWrite { get; }
        bool Write(string text);
        void Revert();
    }

    internal abstract class Value<T>(EditField<T> field, string? unit) : IValue
    {
        protected EditField<T> Field { get; } = field;
        public string? Unit => unit;
        public Draft Owner => Field.Owner;
        public string Address => Field.Address;
        public bool Changed => Field.IsChanged;
        public bool Invalid => Field.InvalidText != null;
        // A failed seconds input must never become editable as milliseconds.
        public string Display() => Field.Invalid is { } pending && pending.Unit == unit
            ? pending.Text : Format(Field.Value);
        protected abstract string Format(T value);
        public abstract bool CanWrite { get; }
        public abstract bool Write(string text);
        public void Revert() => Field.Revert();
    }

    internal sealed class Custom<T>(EditField<T> field, Func<T, string> format,
        Func<string, (bool Success, T Value)>? parse) : Value<T>(field, null)
    {
        protected override string Format(T value) => format(value);
        public override bool CanWrite => parse != null;
        public override bool Write(string text) => Field.SetInput(text, parse!);
    }

    internal EditCell(Func<EditAccess> access, IValue value, bool text)
        => (this.access, this.value, IsText) = (access, value, text);

    /// <summary>Current access after applying binding restrictions.</summary>
    public EditAccess Access
    {
        get
        {
            _ = value.Changed; // Check generation and row before evaluating the application policy.
            var current = access();
            return value.CanWrite ? current : current.Restrict(new(EditMode.ReadOnly));
        }
    }
    /// <summary>Visible input or formatted value. Hidden cells return null.</summary>
    public string? Text => Access.Visible ? value.Display() : null;
    /// <summary>Whether this visible cell contains a changed value.</summary>
    public bool IsChanged => Access.Visible && value.Changed;
    /// <summary>Whether this visible cell contains unconverted input.</summary>
    public bool IsInvalid => Access.Visible && value.Invalid;

    // Direct entry preserves malformed text. A paste instead rolls the entire rectangle back.
    /// <summary>Attempt direct input. A failed conversion retains the invalid text for correction.</summary>
    public bool Input(string text) => Access.CanEdit && Stage(text);
    // Desktop commands check current access before reverting the bound field.
    // デスクトップ側で操作時の編集権限を確認し、表示位置によらず元の項目に戻す。
    internal void Revert() => value.Revert();
    internal bool Stage(string text) => value.CanWrite && value.Write(text);
}
