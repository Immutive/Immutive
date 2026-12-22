using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Immutive.Invariants;

// Factories and Validation use the same priority for display and translation audits.
// 単一項目の規則だけに項目別キーを作る。複数項目の文言は宣言順に依存させない。
internal sealed record RuleMessage(Type ResourceType, string Key,
    string? Name = null, object? First = null, object? Second = null)
{
    private static RuleMessage Create(Type resource, Type model, string? member, string code,
        string? name = null, (object? First, object? Second) args = default)
    {
        // Bind once against the neutral catalog. Satellite files translate this key only.
        var catalog = ResourceText.For(resource).Exact(CultureInfo.InvariantCulture);
        bool Defined(string k) => !string.IsNullOrWhiteSpace(ResourceText.GetString(catalog, k));
        var modelKey = model.Name + "_" + code;
        var fieldKey = member == null ? null : model.Name + "_" + member + "_" + code;
        var key = fieldKey != null && Defined(fieldKey) ? fieldKey :
            Defined(modelKey) ? modelKey : Defined(code) ? code :
            name == null ? modelKey : fieldKey ?? modelKey;
        return new(resource, key, name, args.First, args.Second);
    }

    internal static RuleMessage? Rule(Type model, Type? resource, string code, IReadOnlyList<string> members) =>
        resource == null ? null : Create(resource, model, members.Count == 1 ? members[0] : null, code);

    internal static RuleMessage? For(Type model, Type? resource, string? member, ValidationAttribute attribute)
    {
        resource = attribute.ErrorMessageResourceType ?? resource;
        if (resource == null) return null;
        string code = attribute.GetType().Name;
        if (code.EndsWith("Attribute", StringComparison.Ordinal)) code = code[..^9];
        (object?, object?) args = attribute switch
        {
            RangeAttribute a => (a.Minimum, a.Maximum),
            StringLengthAttribute a => (a.MaximumLength, a.MinimumLength),
            MinLengthAttribute a => (a.Length, null),
            MaxLengthAttribute a => (a.Length, null),
            LengthAttribute a => (a.MinimumLength, a.MaximumLength),
            RegularExpressionAttribute a => (a.Pattern, null),
            _ => (null, null)
        };
        if (attribute.ErrorMessageResourceName is { } key)
            return new(resource, key, member ?? model.Name, args.Item1, args.Item2);
        return Create(resource, model, member, code, member ?? model.Name, args);
    }

    internal bool HasTranslation(CultureInfo language) =>
        !string.IsNullOrWhiteSpace(ResourceText.GetString(ResourceText.For(ResourceType).Exact(language), Key));

    internal string? Read(CultureInfo language, Func<CultureInfo, string?>? label, string? labelKey = null)
    {
        ArgumentNullException.ThrowIfNull(language);
        var format = ResourceText.Read(ResourceType, Key, language);
        if (string.IsNullOrWhiteSpace(format)) return null;
        if (Name == null) return format;
        var display = labelKey == null ? label?.Invoke(language) : ResourceText.Read(ResourceType, labelKey, language);
        try { return string.Format(language, format, display ?? Name, First, Second); }
        catch (FormatException) { return null; }
    }
}
