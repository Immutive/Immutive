using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;

namespace Immutive.StructuralView;

internal sealed record ValidationText(RuleMessage? Message, MemberInfo? Member = null,
    string? FallbackCode = null, Violation? Failure = null)
{
    internal static ValidationText? Rule(Type type, string code, IReadOnlyList<string> members) =>
        RuleMessage.Rule(type, Resource(type), code, members) is { } message ? new(message) : null;

    internal static ValidationText? For(MemberInfo member, ValidationAttribute attribute)
    {
        var type = member as Type ?? member.DeclaringType!;
        var message = RuleMessage.For(type, Resource(type), member is Type ? null : member.Name, attribute);
        // Factory errors fall back to their stable code in every view. Ordinary
        // annotations keep their own ErrorMessage, including custom text.
        if (attribute is RangeAttribute or RequiredAttribute &&
            type.IsDefined(typeof(GenerateInvariantFactoryAttribute), false))
            return new(message, member, attribute.GetType().Name);
        return message == null ? null : new(message, member is Type ? null : member);
    }

    private static Type? Resource(Type type) => Engine.ReflectionPresentation.DefaultResource(type)?.ResourceType;

    internal string? Read(CultureInfo language) =>
        Failure?.GetMessage(language) ??
        Message?.Read(language, Member == null ? null : Engine.ReflectionPresentation.Label(Member)) ?? FallbackCode;
}
