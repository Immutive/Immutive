using System.Globalization;
using Immutive.StructuralView.Inputs;

namespace Immutive.StructuralView.Editing;

/// <summary>Why input could not produce a storage value.</summary>
public enum EditInputError
{
    /// <summary>The input is incomplete or malformed.</summary>
    Format,
    /// <summary>The value is outside the supported numeric range.</summary>
    Overflow,
    /// <summary>Converting back would change the parsed view value.</summary>
    Inexact
}

internal sealed record InvalidInput(string Text, string? Unit, EditInputError Error);

/// <summary>Reusable typed conversions for the fields of one schema instance. Configure before binding any views.</summary>
public sealed class EditConversions
{
    private readonly Dictionary<string, object> rules = new(StringComparer.Ordinal);
    private DefinitionContext? context;

    // Derived schemas can assign the same public ID to different fields of the same type.
    private void RequireSchema(DefinitionContext owner)
    {
        if (context != null && !ReferenceEquals(context, owner))
            throw new ArgumentException("Conversions belong to another schema. Register them on the edited schema.");
    }

    // Keep the schema placement, never the example row or its session.
    private sealed record Rule<T>(string Unit, bool Text, Func<T, CultureInfo, string> Format,
        Func<string, CultureInfo, (T Value, EditInputError? Error)>? Parse);

    /// <summary>Define the unit for a field or an entire repeated column. Omit the inverse to make it read-only.
    /// The inverse must round-trip through toView. Formatting may round. Use a distinct unit for each representation.</summary>
    public EditConversions Add<T, TView>(EditField<T> example, string unit,
        Func<T, TView> toView, Func<TView, T>? fromView = null,
        Func<TView, CultureInfo, string>? format = null, Func<string, CultureInfo, TView>? parse = null)
    {
        ArgumentNullException.ThrowIfNull(example);
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        ArgumentNullException.ThrowIfNull(toView);
        string id = example.Id;
        RequireSchema(example.Owner.Context);
        if (fromView != null && parse == null && !Scalar<TView>.Supported)
            throw new ArgumentException("Supply a parser for this view type.", nameof(parse));

        (T, EditInputError?) Read(string text, CultureInfo culture)
        {
            try
            {
                TView value;
                if (parse != null) value = parse(text, culture);
                else
                {
                    var result = Scalar<TView>.ParseExact(text, culture, requireRoundTrip: true);
                    if (result.Error != null) return (default!, result.Error);
                    value = result.Value;
                }
                var stored = fromView!(value);
                return EqualityComparer<TView>.Default.Equals(toView(stored), value)
                    ? (stored, null) : (default!, EditInputError.Inexact);
            }
            catch (OverflowException) { return (default!, EditInputError.Overflow); }
            catch (FormatException) { return (default!, EditInputError.Format); }
        }

        format ??= Scalar<TView>.Format;
        rules.Add(id, new Rule<T>(unit, typeof(TView) == typeof(string),
            (v, c) => format(toView(v), c), fromView == null ? null : Read));
        context ??= example.Owner.Context;
        return this;
    }

    /// <summary>Bind a live field with its access policy. Unconfigured fields use standard scalar formatting.</summary>
    public EditCell Bind<T>(EditField<T> field, Func<EditAccess> access, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(access);
        return Bind(field, field.Id, access, culture ?? CultureInfo.CurrentCulture);
    }

    internal EditCell Bind<T>(EditField<T> field, string id, Func<EditAccess> access, CultureInfo culture)
    {
        RequireSchema(field.Owner.Context);
        if (!rules.TryGetValue(id, out var entry)) return Standard(field, access, culture);
        if (entry is not Rule<T> rule) throw new ArgumentException("Different storage type.", nameof(field));
        return new(access, new Conversion<T>(field, culture, rule), rule.Text);
    }

    internal static EditCell Standard<T>(EditField<T> field, Func<EditAccess> access, CultureInfo culture) =>
        new(access, new Conversion<T>(field, culture, null), typeof(T) == typeof(string));

    // Keep field, culture and rule together to avoid two delegate allocations per cell.
    // セルの書式・入力ごとにデリゲートを作らず、同じ型付きの項目と変換規則を使う。
    private sealed class Conversion<T>(EditField<T> field, CultureInfo culture, Rule<T>? rule)
        : EditCell.Value<T>(field, rule?.Unit)
    {
        protected override string Format(T value) =>
            rule == null ? Scalar<T>.Format(value, culture) : rule.Format(value, culture);

        public override bool CanWrite => rule == null ? Scalar<T>.Supported : rule.Parse != null;

        public override bool Write(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var result = rule == null ? Scalar<T>.ParseExact(text, culture) : rule.Parse!(text, culture);
            if (result.Error is { } error)
            {
                Field.Reject(new(text, Unit, error));
                return false;
            }
            Field.Set(result.Value);
            return true;
        }
    }
}
