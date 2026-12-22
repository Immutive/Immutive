namespace Immutive.StructuralView;

/// <summary>宣言型の値を一つの単一値として取得します。メンバーへの指定を型への指定より優先します。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface |
    AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class StructureSchemaScalarAttribute : Attribute;

/// <summary>値の構造を展開します。単一値として扱う型のうち一つのメンバーだけを展開するときにも使えます。</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface |
    AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
public sealed class StructureSchemaStructureAttribute : Attribute;
