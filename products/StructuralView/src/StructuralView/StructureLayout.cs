namespace Immutive.StructuralView;

/// <summary>表で、繰り返しの各要素とその項目を並べる方法です。</summary>
public enum StructureTableShape
{
    /// <summary>表示パスと値を並べます。グループ自体にも一行を使います。</summary>
    Path,
    /// <summary>各項目を一行にして、要素のキーや位置、項目名、値を並べます。</summary>
    Long,
    /// <summary>各要素を一行にして、項目別に値を横に並べます。</summary>
    Wide
}

/// <summary>取得済みのツリーや比較を出力するときの配置です。</summary>
public abstract record StructureLayout
{
    private StructureLayout(StructureTableShape shape = StructureTableShape.Path)
        => InlineValues = shape == StructureTableShape.Wide;

    /// <summary>変更前後の値を同じ欄に並べます。既定は横持ちの表で true、それ以外で false です。</summary>
    public bool InlineValues { get; init; }

    /// <summary>比較表で優先する表示順です。既定は変更後です。</summary>
    public StructureComparisonOrder ComparisonOrder
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    } = StructureComparisonOrder.After;

    /// <summary>追加・削除や構造変更があった位置から表示する子孫の深さです。既定の 0 ではその位置だけ、null では全体を表示します。</summary>
    /// <remarks>表示上の階層を省略しても、深さは元のツリーで数えます。元の差分の数は変わりません。</remarks>
    public int? ChangedSubtreeDepth
    {
        get;
        init => field = value is < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value;
    } = 0;

    // A record has a protected copy constructor. External records cannot implement this member.
    internal abstract StructureTableShape TableShape { get; }

    /// <summary>単一のツリーは入れ子のリスト、比較は階層付きの表で表示します。</summary>
    public sealed record Tree : StructureLayout
    {
        internal override StructureTableShape TableShape => StructureTableShape.Path;
    }

    /// <summary>項目を表に並べます。異なる一覧を横持ちにすると一覧ごとに表を分けます。</summary>
    public sealed record Flat : StructureLayout
    {
        /// <summary>表の形を指定します。省略すると表示パスと値を並べます。</summary>
        public Flat(StructureTableShape shape = StructureTableShape.Path) : base(shape) => Shape = Validate(shape);

        /// <summary>項目の並べ方です。</summary>
        public StructureTableShape Shape { get; }

        /// <summary>項目名に親の名前を含めます。</summary>
        public bool UseFullPath { get; init; } = true;

        internal override StructureTableShape TableShape => Shape;
    }

    /// <summary>指定した深さのグループごとに見出しを付け、表を分けます。</summary>
    public sealed record Grouped : StructureLayout
    {
        /// <summary>表の形を指定します。省略するとグループからの表示パスと値を並べます。</summary>
        public Grouped(StructureTableShape shape = StructureTableShape.Path) : base(shape) => Shape = Validate(shape);

        /// <summary>項目の並べ方です。</summary>
        public StructureTableShape Shape { get; }

        /// <summary>ルートを 0 とした見出しの深さです。1 以上を指定します。</summary>
        public int Depth
        {
            get;
            init
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
                field = value;
            }
        } = 1;

        internal override StructureTableShape TableShape => Shape;
    }

    private static StructureTableShape Validate(StructureTableShape shape) =>
        Enum.IsDefined(shape) ? shape : throw new ArgumentOutOfRangeException(nameof(shape));
}
