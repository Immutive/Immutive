using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;

namespace Immutive.StructuralView;

internal sealed record ValidationText(RuleMessage Message, MemberInfo? Member = null)
{
    internal StructureResourceKey Template => new(Message.ResourceType, Message.Key);

    internal static ValidationText? Rule(Type type, string code) =>
        RuleMessage.Rule(type, Resource(type), code) is { } message ? new(message) : null;

    internal static ValidationText? For(MemberInfo member, ValidationAttribute attribute)
    {
        var type = member as Type ?? member.DeclaringType!;
        var message = RuleMessage.For(type, Resource(type), member is Type ? null : member.Name, attribute);
        return message == null ? null : new(message, member is Type ? null : member);
    }

    private static Type? Resource(Type type) => Engine.ReflectionPresentation.DefaultResource(type)?.ResourceType;

    internal string? Read(CultureInfo language) =>
        Message.Read(language, Member == null ? null : Engine.ReflectionPresentation.Label(Member));
}
