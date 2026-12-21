using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Immutive.Invariants;

// Both generated factories and Validation keep only the template and formatting arguments.
// 生成と検証で同じ書式を使い、入力値、モデル、判定時の言語を保持しない。
internal sealed record RuleMessage(Type ResourceType, string Key, string? Name = null, object? First = null, object? Second = null)
{
    internal static RuleMessage? Rule(Type model, Type? resource, string code) =>
        resource == null ? null : new(resource, model.Name + "_" + code);

    internal static RuleMessage? For(Type model, Type? resource, string? member, ValidationAttribute attribute)
    {
        resource = attribute.ErrorMessageResourceType ?? resource;
        if (resource == null) return null;
        string code = attribute.GetType().Name;
        if (code.EndsWith("Attribute", StringComparison.Ordinal)) code = code[..^9];
        var key = attribute.ErrorMessageResourceName ??
            (member == null ? model.Name : model.Name + "_" + member) + "_" + code;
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
        return new(resource, key, member ?? model.Name, args.Item1, args.Item2);
    }

    internal string? Read(CultureInfo language, Func<CultureInfo, string?>? label, string? labelKey = null)
    {
        var format = ResourceText.Read(ResourceType, Key, language);
        if (string.IsNullOrWhiteSpace(format)) return null;
        if (Name == null) return format;
        var display = labelKey == null ? label?.Invoke(language) : ResourceText.Read(ResourceType, labelKey, language);
        try { return string.Format(language, format, display ?? Name, First, Second); }
        catch (FormatException) { return null; }
    }
}
