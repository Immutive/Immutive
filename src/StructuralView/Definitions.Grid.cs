using System.Globalization;
using G = Immutive.StructuralView.Engine.Generated;
using ArrayShape = Immutive.StructuralView.Engine.ResultArray<(int LowerBound, int Length)>;

namespace Immutive.StructuralView;

/// <summary>矩形配列の各次元の範囲と、実際の添字で照合する要素の集まりです。</summary>
public sealed class StructureGrid<T, TCell>
{
    internal StructureGrid(StructureSelection<T> shape, StructureRepeat<T, TCell> cells)
        => (Shape, Cells) = (shape, cells);

    /// <summary>次元ごとの下限と長さを選びます。要素が 0 件でも取得できます。</summary>
    public StructureSelection<T> Shape { get; }
    /// <summary>各次元の実際の添字で要素を選べる繰り返しです。</summary>
    public StructureRepeat<T, TCell> Cells { get; }

    /// <summary>グループ内でこの配列を選びます。</summary>
    /// <remarks>グループが二段なら <c>grid.In(outer.GroupOf(inner))</c> のように、元の配列の宣言に対して一度だけ In を呼びます。</remarks>
    public StructureGrid<TParent, TCell> In<TParent>(StructureGroup<TParent, T> group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return new(group.Get(DeclaredShape(throughElement: false)), group.Repeat(Cells));
    }

    /// <summary>指定した繰り返し要素の内側でこの配列を選びます。</summary>
    /// <remarks>要素内のグループを経由する場合は <c>grid.In(element.Group(inner))</c> のように経路を先に組み立てます。</remarks>
    public StructureGrid<TParent, TCell> In<TParent>(StructureElementSelection<TParent, T> element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return new(element.Get(DeclaredShape(throughElement: true)), element.Repeat(Cells));
    }

    private StructureField<T, ArrayShape> DeclaredShape(bool throughElement)
    {
        if (Shape is StructureField<T, ArrayShape> field) return field;
        string route = Cells.OuterSelectors.Length > 0
            ? "parent.Repeat(items) followed by the element selector"
            : throughElement ? "element.Group(inner)" : "outer.GroupOf(inner)";
        throw new ArgumentException($"This grid is already placed. Build the path with {route}, then call In once on the original grid.");
    }
}

public sealed partial class StructureBuilder<T>
{
    /// <summary>矩形配列の各要素を単一値として登録します。</summary>
    public StructureGrid<T, TCell> GridValues<TArray, TCell>(string id, Func<T, TArray> read,
        Func<CultureInfo, string?>? label = null, int? order = null, Func<TCell, CultureInfo, string?>? valueLabel = null)
    {
        var scalar = G.GeneratedSchema<TCell>.ConfiguredScalar(null, null, null, valueLabel);
        var cell = StructureSchema<TCell>.FromCatalog(scalar.CreateFieldCatalog(new(id)), new(new object()));
        return RegisterGrid(id, read, scalar, cell, () => cell, label, order);
    }

    /// <summary>矩形配列の各要素に同じ定義を使います。要素の照合には配列の座標を使います。</summary>
    public StructureGrid<T, TCell> Grid<TArray, TCell>(string id, Func<T, TArray> read,
        StructureSchema<TCell> cell, Func<CultureInfo, string?>? label = null, int? order = null)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return RegisterGrid(id, read, cell.ReusableElement(), cell, () => cell, label, order);
    }

    /// <summary>相互参照する宣言を矩形配列の各要素に使います。</summary>
    public StructureGrid<T, TCell> GridReference<TArray, TCell>(string id, Func<T, TArray> read,
        StructureDeclaration<TCell> cell, Func<CultureInfo, string?>? label = null, int? order = null)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return RegisterGrid(id, read, cell.Reference, cell, () => cell.Schema, label, order);
    }

    private StructureGrid<T, TCell> RegisterGrid<TArray, TCell>(string id, Func<T, TArray> read,
        G.GeneratedSchema<TCell> definition, object child, Func<StructureSchema<TCell>> cell,
        Func<CultureInfo, string?>? label, int? order)
    {
        builder.Add(context.NewMember(id), read, G.GeneratedSchemaFactory.Rectangular<TArray, TCell>(() => definition), label, order);
        var grid = new DefinitionContext(new object());
        grid.Register("Shape", typeof(ArrayShape));
        if (child is StructureDeclaration<TCell> declaration)
            grid.RegisterReference("Cells", typeof(TArray), declaration, repeated: true);
        else grid.Register("Cells", typeof(TArray), child, cell().Context, repeated: true);
        context.Register(id, typeof(TArray), child: grid);
        var path = HandlePath(id);
        return new(new StructureField<T, ArrayShape>(HandleContext, path.Concat(DefinitionPath.Members(["Shape"]))),
            new(HandleContext, path.Concat(DefinitionPath.Members(["Cells"])), [], cell));
    }
}
