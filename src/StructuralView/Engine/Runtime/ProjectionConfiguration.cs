using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;

namespace Immutive.StructuralView.Engine;

/// <summary>比較結果を変更せずに出力構造を変換する不変設定です。</summary>
// A builder holds one sparse override per scope; each operation owns an axis.
internal sealed class ProjectionConfiguration
{
    internal ProjectionRules Rules { get; }
    internal ProjectionConfiguration(ProjectionRules rules) => Rules=rules;
    /// <summary>既定設定を表す不変インスタンス。</summary>
    public static ProjectionConfiguration Empty { get; } = new(ProjectionRules.Empty);
    /// <summary>独立した設定Builderを生成します。</summary>
    public static ProjectionConfigurationBuilder CreateBuilder() => new();
}

/// <summary>型・メンバー・元パスの投影設定を構築する可変Builder。</summary>
internal sealed class ProjectionConfigurationBuilder
{
    internal ProjectionConfigurationBuilder() { }
    private readonly Dictionary<Type,ProjectionOverride> types=[];
    private readonly Dictionary<(Type,string),ProjectionOverride> members=[];
    private readonly Dictionary<StructurePath,ProjectionOverride> paths=[];
    private bool useDefaults=true;

    /// <summary>属性由来の既定設定を使用するか指定します。</summary>
    /// <param name="enabled">trueなら既定を使用。</param>
    public ProjectionConfigurationBuilder UseDefaults(bool enabled)
    {
        useDefaults=enabled;
        return this;
    }

    /// <summary>指定した宣言型の設定スコープを取得します。</summary>
    /// <typeparam name="T">対象の宣言型。</typeparam>
    public ProjectionTypeScope<T> For<T>() => new(this);
    /// <summary>元の比較パスに対する設定スコープを取得します。</summary>
    /// <param name="path">元パス。</param>
    public ProjectionScope At(StructurePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new(update=>Update(paths,path,update));
    }

    /// <summary>現在の設定から独立した不変スナップショットを生成します。</summary>
    public ProjectionConfiguration Build() => new(new(types.ToImmutableDictionary(),
        members.ToImmutableDictionary(),paths.ToImmutableDictionary(),useDefaults));

    internal void UpdateType(Type type,Func<ProjectionOverride,ProjectionOverride> update)
        => Update(types,type,update);
    internal void UpdateMember(Type declaringType,string name,Func<ProjectionOverride,ProjectionOverride> update)
        => Update(members,(declaringType,name),update);

    private static void Update<TKey>(Dictionary<TKey,ProjectionOverride> rules,TKey key,
        Func<ProjectionOverride,ProjectionOverride> update) where TKey:notnull
    {
        var previous=rules.TryGetValue(key,out var rule)?rule:new ProjectionOverride();
        rules[key]=update(previous);
    }
}

/// <summary>一つの投影スコープの設定。同一軸の矛盾する指定は拒否します。</summary>
internal class ProjectionScope
{
    private readonly Action<Func<ProjectionOverride,ProjectionOverride>> update;
    internal ProjectionScope(Action<Func<ProjectionOverride,ProjectionOverride>> update) => this.update=update;
    private static InvalidOperationException Conflict(string axis) => new($"Conflicting projection {axis} rules in the same scope.");

    /// <summary>出力から除外します。元の比較対象は変更しません。</summary>
    public ProjectionScope Ignore()=>Inclusion(true);
    /// <summary>出力からの除外を解除します。</summary>
    public ProjectionScope Include()=>Inclusion(false);

    private ProjectionScope Inclusion(bool ignore)
    {
        update(r=>r.Ignore is bool old && old!=ignore
            ? throw Conflict("inclusion") : r with {Ignore=ignore});
        return this;
    }

    /// <summary>表示順を指定します。</summary>
    /// <param name="order">明示順序。nullは順序指定を解除。</param>
    public ProjectionScope Order(int? order)
    {
        update(r=>(r.Order.HasValue||r.ClearOrder) &&
            (r.Order!=order||r.ClearOrder!=(order is null))
            ? throw Conflict("order") : r with {Order=order,ClearOrder=order is null});
        return this;
    }

    /// <summary>Objectの子を親へ昇格します。</summary>
    /// <param name="enabled">昇格を有効にするか。</param>
    /// <param name="composeName">元メンバー名を連結するか。</param>
    /// <param name="separator">名前連結の区切り。</param>
    public ProjectionScope Flatten(bool enabled=true,bool composeName=false,string separator=".")
    {
        ArgumentNullException.ThrowIfNull(separator);
        // Disabling flatten leaves the name-composition axes alone.
        update(r=>(r.Flatten.HasValue && r.Flatten!=enabled) ||
            (enabled && ((r.ComposeName.HasValue && r.ComposeName!=composeName) ||
                         (r.Separator is not null && (r.Separator!=separator || r.SeparatorProvider is not null))))
            ? throw Conflict("flatten") : r with
            {
                Flatten=enabled,
                ComposeName=enabled?composeName:r.ComposeName,
                Separator=enabled?separator:r.Separator,
                SeparatorProvider=enabled?null:r.SeparatorProvider
            });
        return this;
    }

    /// <summary>子を昇格し、表示時に指定のカルチャ依存区切りで名前を合成します。</summary>
    /// <param name="separatorProvider">UICultureから区切りを解決します。null戻り値はピリオド、空文字は有効です。</param>
    public ProjectionScope FlattenWithName(Func<CultureInfo,string?> separatorProvider)
    {
        ArgumentNullException.ThrowIfNull(separatorProvider);
        update(r=>r.Flatten==false || r.ComposeName==false ||
            (r.Separator is not null && (r.Separator!="." || r.SeparatorProvider!=separatorProvider))
            ? throw Conflict("flatten") : r with
            {
                Flatten=true, ComposeName=true, Separator=".", SeparatorProvider=separatorProvider
            });
        return this;
    }

    /// <summary>キー付きシーケンスを投影位置による連番表示にします。</summary>
    public ProjectionScope AsList()=>Shape(ProjectionShape.AsList);
    /// <summary>Mapを合成エントリ・キー・値へ展開します。</summary>
    public ProjectionScope AsEntries()=>Shape(ProjectionShape.AsEntries);
    /// <summary>元の構造形状を用います。</summary>
    public ProjectionScope OriginalShape()=>Shape(ProjectionShape.Original);

    private ProjectionScope Shape(ProjectionShape shape)
    {
        update(r=>r.Shape.HasValue && r.Shape!=shape
            ? throw Conflict("shape") : r with {Shape=shape});
        return this;
    }

    /// <summary>表示キーの取得元を指定します。比較用Identityは変更しません。</summary>
    /// <param name="kind">取得元。</param>
    /// <param name="memberId">Memberの場合のみ元の比較用メンバーID。</param>
    public ProjectionScope DisplayKey(DisplayKeyKind kind,string? memberId=null)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        if(kind==DisplayKeyKind.Member?string.IsNullOrWhiteSpace(memberId):memberId is not null)
            throw new ArgumentException("Only the member display-key kind requires a nonempty member ID.",nameof(memberId));
        var key=new DisplayKeyRule(kind,memberId);
        update(r=>r.ClearDisplayKey || r.DisplayKey is not null && r.DisplayKey!=key
            ? throw Conflict("display key") : r with {DisplayKey=key});
        return this;
    }

    /// <summary>明示的な表示キー設定を解除します。</summary>
    public ProjectionScope ResetDisplayKey()
    {
        update(r=>r.DisplayKey is not null
            ? throw Conflict("display key") : r with {ClearDisplayKey=true});
        return this;
    }
}

/// <summary>宣言型単位の投影設定。</summary>
/// <typeparam name="T">対象の宣言型。</typeparam>
internal sealed class ProjectionTypeScope<T> : ProjectionScope
{
    private readonly ProjectionConfigurationBuilder builder;
    internal ProjectionTypeScope(ProjectionConfigurationBuilder builder)
        : base(update=>builder.UpdateType(typeof(T),update)) => this.builder=builder;
    /// <summary>直接の宣言メンバーを設定します。</summary>
    /// <typeparam name="TValue">メンバーの宣言型。</typeparam>
    /// <param name="selector">直接のメンバーを選ぶ式。</param>
    public ProjectionScope Member<TValue>(Expression<Func<T,TValue>> selector)
    {
        var member=InspectionSelector.Resolve(selector);
        return new(update=>builder.UpdateMember(member.DeclaringType!,member.Name,update));
    }
}
