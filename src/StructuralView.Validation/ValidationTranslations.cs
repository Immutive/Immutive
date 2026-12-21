using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace Immutive.StructuralView;

public static partial class StructureValidation
{
    /// <summary>検証規則のメッセージを含め、指定した言語のファイルにない翻訳を調べます。</summary>
    /// <remarks>モデルを構築せずに宣言をたどります。動的なエラー文言には追加のキーを指定してください。</remarks>
    [RequiresUnreferencedCode("Preserve model members, validation attributes and rule methods.")]
    public static IReadOnlyList<StructureResourceKey> GetMissingTranslations<T>(this StructureSchema<T> schema,
        CultureInfo uiCulture, bool includeValidation, params StructureResourceKey[] additionalResources)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(uiCulture);
        ArgumentNullException.ThrowIfNull(additionalResources);
        if (!includeValidation) return schema.GetMissingTranslations(uiCulture, additionalResources);

        // Walk the finite declaration graph, including recursive, shared and mounted definitions.
        // 共有・再帰する定義単位で検査する。入力、取得関数、検証規則は実行しない。
        var missing = new HashSet<StructureResourceKey>(schema.GetMissingTranslations(uiCulture, additionalResources));
        foreach (var shape in schema.Catalog.ObjectShapes())
        {
            var type = shape.Type;
            AddAttributes(type);
            var members = Members(type);
            foreach (var field in shape.Members!)
                if (members.TryGetValue(field.Identity.Id, out var member))
                    AddAttributes(member);

            foreach (var rule in RulesFor(type))
                Check(ValidationText.Rule(type, rule.Attribute.Code ?? rule.Method.Name, rule.Attribute.Members));
        }
        return missing.ToImmutableArray();

        void Check(ValidationText? text)
        {
            if (text?.Message is { } message && message.InLanguage(uiCulture) == null)
                missing.Add(new(message.ResourceType, message.MissingKey));
        }

        void AddAttributes(MemberInfo member)
        {
            foreach (var attribute in Attributes(member))
                Check(ValidationText.For(member, attribute));
        }
    }
}
