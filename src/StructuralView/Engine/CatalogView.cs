using Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView.Engine;

// 追加の宣言ごとに一つ作る。入力や変換結果はここには置かない。
internal sealed class ScalarView<T, TView>(Func<T, TView> map)
{
    internal TView Apply(T input) => map(input)
        ?? throw new InvalidOperationException("A bulk scalar view cannot be null.");
}

// 同じ対象に複数の変換を追加できる。通常は 1 件なので変換ごとに 1 件だけ保持する。
internal sealed class ViewResult(object source, object result, ViewResult? next)
{
    internal static object? Find(ViewResult? entry, object key)
    {
        for (; entry is not null; entry = entry.Next)
            if (ReferenceEquals(entry.Source, key)) return entry.Result;
        return null;
    }

    private object Source => source;
    private object Result => result;
    private ViewResult? Next => next;
}

// 通常のオブジェクトに付くキャッシュ。入力が同じ参照でも、別の配置や評価には伝えない。
internal sealed class ViewFrame(TraversalState parent, object? tracked) : TraversalState(parent, tracked)
{
    // Lazy<T> が要求する既定コンストラクターを、利用者の型に要求しない。
    private readonly record struct Mapped<TValue>(TValue Value);

    private ViewResult? first;

    internal TView Read<T, TView>(ScalarView<T, TView> source, T input)
    {
        Lazy<Mapped<TView>> result;
        lock (this)
        {
            if (ViewResult.Find(first, source) is Lazy<Mapped<TView>> cached) result = cached;
            else
            {
                result = Start(source, input);
                first = new(source, result, first);
            }
        }
        // 利用者の変換は他の計算モデルを妨げない。例外と再入の扱いも全項目で共有する。
        return result.Value.Value;

        static Lazy<Mapped<TView>> Start(ScalarView<T, TView> source, T value) =>
            new(() => new Mapped<TView>(source.Apply(value)));
    }
}

internal interface IViewMember<T>
{
    IVisitMember<T> Bind(IReadOnlyList<T> elements, ref ViewResult? views);
}

internal interface IViewScalar
{
    PathSegment.Member AddTo<T, TView>(CatalogAddition.Batch<T> batch, ScalarView<T, TView> view,
        FieldDefinition field, Delegate getter, DefinitionFieldRule? rule);
}

// 宣言された値型で getter を受ける。動的呼び出しや実行時の型生成は不要。
internal sealed partial class ScalarBinding<T> : IViewScalar
{
    PathSegment.Member IViewScalar.AddTo<TItem, TView>(CatalogAddition.Batch<TItem> batch,
        ScalarView<TItem, TView> view, FieldDefinition field, Delegate getter, DefinitionFieldRule? rule)
    {
        var binding = this;
        if (rule is DefinitionFieldRule<T> typed && (typed.ApplyComparer || typed.HasFormat))
        {
            var comparison = typed.ApplyComparer ? new(typed.Comparer!, typed.Contract?.ComparisonId) : equality;
            var format = typed.HasFormat ? typed.Format : null;
            binding = new(comparison, format is null ? Formatter :
                (value, culture) => format((T)value!, culture) ?? Formatter?.Invoke(value, culture), StandardFormatter);
        }
        return batch.AddView(view, field, (Func<TView, T>)getter, binding);
    }
}

internal abstract partial class CatalogAddition
{
    internal sealed partial class Batch<T>
    {
        internal PathSegment.Member AddView<TView, TValue>(ScalarView<T, TView> view, FieldDefinition field,
            Func<TView, TValue> getter, ScalarBinding<TValue> binding)
            => Register(new View<T, TView, TValue>(owner, field.Member!, scope?.Definition,
                view, getter, binding, field.Variant));
    }

    private sealed class View<T, TView, TValue>(CatalogId owner, PathSegment.Member member, GeneratedSchema<T>? scope,
        ScalarView<T, TView> view, Func<TView, TValue> getter, ScalarBinding<TValue> binding, CatalogVariantDescriptor? variant)
        : For<T>(owner, new(member.Id), member.Label, scope, true, member), IViewMember<T>
    {
        internal override Type ValueType => typeof(TValue);
        private CatalogShape Shape() => new(typeof(TValue), CatalogKind.Scalar, Variant: variant);

        private StructureNode Inspect(T input, TraversalState state, PathSegment segment)
            => binding.CreateNode(getter(((ViewFrame)state).Read(view, input)), segment);

        internal override BoundGeneratedMember<T> Generated()
            => new(Member, Inspect, () => binding, null, null, Shape, null, this);

        protected override BoundReflectionMember BindReflection()
            => new(Member, static value => value, new ReflectedValue(this), null,
                new ElementMember<T>(Member, binding, View: this), HasView: true);

        private sealed class ReflectedValue(View<T, TView, TValue> source) : ReflectionPlan
        {
            internal override CatalogShape DescribeCatalog() => source.Shape();
            internal override StructureNode InspectNode(object? value, TraversalState state, PathSegment segment)
                => source.Inspect((T)value!, state, segment);
        }

        // 単一値だけを持つ要素では、他の単一値と同様に元の添字を使う。
        // 必要な位置だけを評価し、同じ変換から得た全項目で位置ごとの結果と失敗を共有する。
        public IVisitMember<T> Bind(IReadOnlyList<T> elements, ref ViewResult? views)
        {
            if (ViewResult.Find(views, view) is not DeferredInspectionList<TView> mapped)
            {
                mapped = new(elements.Count, i => view.Apply(elements[i]));
                views = new(view, mapped, views);
            }
            return new TypedMember<T, TValue>(binding, Member, elements.Count, i => getter(mapped[i]));
        }
    }
}
