using Result = Immutive.StructuralView.StructureComparison;
using Immutive.StructuralView.Engine;

var cases = new (string Name, Action Run)[]
{
    ("索引の境界: 1/8/9/31/32/33/64項目で同じ選択・遅延評価", IndexBoundaries),
    ("定義構築: 明示定義とReflectionの構造・取得を一致させる", ProviderParity),
    ("共有定義: 同じ子でも親ごとの参照と値を分離", SharedOccurrences),
    ("有限定義: 同じCLR型を入れ子にしても再帰と誤認しない", FiniteSameType),
    ("再帰定義: 深さ付き探索・有限選択・全体評価", RecursiveSelection),
    ("再帰定義: 入力循環を遅延検出し例外を共有", RecursiveInputFailure),
    ("識別規則: 小さいグラフでも重複メンバーを拒否", DuplicateMember),
    ("識別規則: 共有先の絶対IDと自動ID衝突を拒否", PinnedIdentity),
    ("Comparer: 全体と選択に複数の項目規則を保持", FullComparers),
    ("Comparer: 再帰の指定経路にだけ規則を適用", RecursiveComparer),
    ("配置: ルート追加・入力変換でも規則と遅延評価を保持", RootPlacement),
    ("配置: 各行追加で元のキー・元要素・型付き値を保持", ElementPlacement),
    ("配置: グループ直下の追加とnull親を保持", DirectPlacement),
    ("配置: グループ内namespaceの取得・選択・構造を一致", GroupPlacement),
    ("配置: 再帰定義への一括追加を元の定義と分離", RecursiveAdditions),
    ("選択: 取得例外と値をツリー・再列挙で共有", SelectedFailure),
    ("選択: 片側一致の条件と独自キー比較を保持", FilterAndKeys),
    ("選択: 複数のキーと位置の重複を保存順に検出", BatchOverlaps),
    ("所有者: 選択の出所を共有定義から分離", OriginOwnership),
    ("構造保存: 再帰と配置を有限に保存し互換性を比較", StructureRoundTrip),
    ("小さいMap: キーだけ選び値のGetterを読まない", MapKeysOnly),
    ("ルートScalar・Sequence・Set: 位置とキーの選択を維持", RootShapes),
    ("多次元配列: 実際の下限と座標の保存復元を維持", RectangularCoordinates),
    ("再帰選択: 評価上限を超える経路を入力前に拒否", DeepSelectionLimit),
};

int failures = 0;
foreach (var (name, run) in cases)
{
    try { run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception error) { failures++; Console.Error.WriteLine($"FAIL {name}\n{error}"); }
}
Console.WriteLine($"Graph regression: {cases.Length - failures}/{cases.Length} passed.");
return failures == 0 ? 0 : 1;

static FieldReference Ref(string id, string path) => new(new(id), new(path));
static FieldSelection Select(string id, string path, params ElementSelector[] rows) => new(Ref(id, path), rows);
static int[] Ints(StructureNode root) => root.EnumerateScalars().Select(x => x.Scalar.Value).OfType<int>().ToArray();
static FieldSchema<Pair> PairSchema() => FieldSchema<Pair>.Define(f =>
{
    f.Scalar(new("A"), x => x.A);
    f.Scalar(new("B"), x => x.B);
});
static FieldSchema<Tree> TreeSchema() => FieldSchema<Tree>.Define(f =>
{
    f.Scalar(new("Value"), x => x.Value);
    f.RepeatSelf(new("Children"), x => x.Children, x => x.Id);
});
static FieldSchema<Row> RowSchema() => FieldSchema<Row>.Define(f =>
{
    f.Scalar(new("Id"), x => x.Id);
    f.Scalar(new("Value"), x => x.Value);
});
static FieldSchema<Batch> BatchSchema() => FieldSchema<Batch>.Define(f =>
    f.Repeat(new("Rows"), x => x.Rows, x => x.Id, RowSchema(), StringComparer.OrdinalIgnoreCase));

static void IndexBoundaries()
{
    foreach (int count in new[] { 1, 8, 9, 31, 32, 33, 64 })
    {
        var schema = FieldSchema<Counter>.Define(f =>
        {
            for (int i = 0; i < count; i++)
            {
                int position = i;
                f.Scalar(new($"F{i:D2}"), input => input.Read(position));
            }
        });
        var catalog = schema.CreateFieldCatalog(new("boundary"));
        var input = new Counter(count);
        Check.Equal(count, catalog.GetChildren().Count());
        Check.False(catalog.IsRecursive);
        var paths = new[] { 0, count - 1 }.Distinct().Select(i => Select("boundary", $"auto:m:F{i:D2}")).ToArray();
        var prepared = catalog.Prepare(paths);
        var saved = prepared.Export();
        _ = catalog.ExportStructure(t => t.FullName!);
        Check.Equal(0, input.Reads.Sum(), "構築・検証・構造保存で入力を読まない");
        var values = prepared.Read(input);
        Check.Equal(paths.Length, values.Count());
        Check.Equal(paths.Length, values.Count());
        Check.Equal(paths.Length, input.Reads.Sum(), "再列挙でGetterを再実行しない");
        Check.Equal(paths.Length, catalog.Restore(saved).Read(new(count)).Count());
        var full = catalog.InspectStructure(new(count));
        Check.Equal(count, Ints(full).Length);
    }
}

static void ProviderParity()
{
    var generated = PairSchema().CreateFieldCatalog(new("pair"));
    var reflected = ReflectionSchema.CreateFieldCatalog<Pair>(new("pair"));
    var first = generated.ExportStructure(t => t.FullName!);
    var second = reflected.ExportStructure(t => t.FullName!);
    Check.Equal(0, first.CompareStructure(second).Count);
    Check.Equal(0, second.CompareStructure(first).Count);
    Check.Sequence(Ints(generated.InspectStructure(new(2, 3))), Ints(reflected.InspectStructure(new(2, 3))));
    foreach (var catalog in new[] { generated, reflected })
    {
        var configured = catalog.WithComparer(Ref("pair", "auto:m:A"), new Modulo());
        Check.False(configured.CompareStructure(new(1, 2), new(11, 2)).HasChanges);
        Check.True(catalog.CompareStructure(new(1, 2), new(11, 2)).HasChanges);
    }
}

static void SharedOccurrences()
{
    var child = PairSchema();
    var schema = FieldSchema<Twins>.Define(f =>
    {
        f.Group(new("Left"), x => x.Left, child);
        f.Group(new("Right"), x => x.Right, child);
    });
    var catalog = schema.CreateFieldCatalog(new("twins"));
    var left = Ref("twins", "auto:m:Left/m:A");
    var right = Ref("twins", "auto:m:Right/m:A");
    Check.True(catalog.TryGetField(left, out var a));
    Check.True(catalog.TryGetField(right, out var b));
    Check.True(a!.Parent != b!.Parent);
    var selected = catalog.Prepare(new FieldSelection(left), new(right));
    Check.Sequence(new[] { 1, 3 }, selected.Read(new(new(1, 2), new(3, 4)))
        .Cast<FieldValue.Present>().Select(v => (int)v.Scalar.Value!));
    Check.Equal(0, catalog.ExportStructure(t => t.FullName!).CompareStructure(catalog.ExportStructure(t => t.FullName!)).Count);
}

static void FiniteSameType()
{
    var leaf = FieldSchema<Link>.Define(f => f.Scalar(new("Value"), x => x.Value));
    var parent = FieldSchema<Link>.Define(f => f.Group(new("Child"), x => x.Child!, leaf));
    var catalog = parent.CreateFieldCatalog(new("link"));
    Check.False(catalog.IsRecursive);
    Check.Equal(2, catalog.GetDescendants().Count());
    Check.Sequence(new[] { 9 }, Ints(catalog.InspectStructure(new(1, new(9, null)))));
}

static void RecursiveSelection()
{
    var catalog = TreeSchema().CreateFieldCatalog(new("tree"));
    Check.True(catalog.IsRecursive);
    Check.Throws<InvalidOperationException>(() => catalog.GetDescendants());
    Check.True(catalog.GetDescendants(maxDepth: 6).Any());
    var first = Ref("tree", "auto:m:Children");
    var second = Ref("tree", "auto:m:Children/e/m:Children");
    var path = Ref("tree", "auto:m:Children/e/m:Children/e/m:Value");
    Check.True(catalog.TryGetField(path, out var definition));
    Check.Equal(typeof(int), definition!.ValueType);
    var selected = catalog.Prepare(new FieldSelection(path, ElementSelector.ByKey(first, "child"), ElementSelector.ByKey(second, "leaf")));
    var input = new Tree("root", 1, [new("child", 2, [new("leaf", 3, [])])]);
    Check.Equal(3, (int)((FieldValue.Present)selected.Read(input).Single()).Scalar.Value!);
    Check.Sequence(new[] { 3, 2, 1 }, Ints(catalog.InspectStructure(input)));
    Check.True(catalog.CompareStructure(input, new("root", 9, input.Children)).HasChanges);
}

static void RecursiveInputFailure()
{
    var catalog = TreeSchema().CreateFieldCatalog(new("tree"));
    var children = new List<Tree>();
    var input = new Tree("loop", 1, children);
    children.Add(input);
    var root = catalog.InspectStructure(input);
    var failure = Check.Throws<InvalidOperationException>(() => Ints(root));
    Check.Same(failure, Check.Throws<InvalidOperationException>(() => Ints(root)));
}

static void DuplicateMember()
{
    Func<CatalogShape> scalar = () => new(typeof(int), CatalogKind.Scalar);
    Check.Throws<ArgumentException>(() => new SharedCatalogGraph(new("duplicate"),
        new(typeof(Pair), CatalogKind.Object, [new(new("A"), scalar), new(new("A"), scalar)])));
}

static void PinnedIdentity()
{
    Func<CatalogShape> scalar = () => new(typeof(int), CatalogKind.Scalar);
    Func<CatalogShape> pinned = () => new(typeof(Pair), CatalogKind.Object, [new(new("A"), scalar, "fixed")]);
    Check.Throws<ArgumentException>(() => new SharedCatalogGraph(new("pins"),
        new(typeof(Twins), CatalogKind.Object, [new(new("Left"), pinned), new(new("Right"), pinned)])));
    Check.Throws<ArgumentException>(() => new SharedCatalogGraph(new("pins"),
        new(typeof(Pair), CatalogKind.Object, [new(new("A"), scalar, "auto:m:B"), new(new("B"), scalar)])));
}

static void FullComparers()
{
    var original = PairSchema().CreateFieldCatalog(new("pair"));
    var a = Ref("pair", "auto:m:A");
    var b = Ref("pair", "auto:m:B");
    var catalog = original.WithComparer(a, new Modulo()).WithComparer(b, new Modulo());
    Check.False(catalog.CompareStructure(new(1, 2), new(11, 12)).HasChanges);
    Check.False(catalog.Prepare(new FieldSelection(a), new(b)).CompareStructure(new(1, 2), new(11, 12)).HasChanges);
    Check.True(original.CompareStructure(new(1, 2), new(11, 12)).HasChanges);
    Check.Throws<ArgumentException>(() => catalog.WithComparer(a, new Modulo()));
    var replaced = catalog.WithReplacedComparer(a, EqualityComparer<int>.Default);
    Check.True(replaced.CompareStructure(new(1, 2), new(11, 2)).HasChanges);
    Check.False(replaced.CompareStructure(new(1, 2), new(1, 12)).HasChanges);
    Check.True(replaced.Prepare(new FieldSelection(a)).CompareStructure(new(1, 2), new(11, 2)).HasChanges);
    Check.False(catalog.CompareStructure(new(1, 2), new(11, 2)).HasChanges, "上書き前の規則は不変");
    Check.Sequence(new[] { 11, 12 }, Ints(catalog.InspectStructure(new(11, 12))));
}

static void RecursiveComparer()
{
    var catalog = TreeSchema().CreateFieldCatalog(new("tree"))
        .WithComparer(Ref("tree", "auto:m:Children/e/m:Value"), new Modulo());
    var first = new Tree("root", 1, [new("child", 2, [])]);
    var equal = new Tree("root", 1, [new("child", 12, [])]);
    Check.False(catalog.CompareStructure(first, equal).HasChanges);
    Check.True(catalog.CompareStructure(first, new("root", 11, equal.Children)).HasChanges);
}

static void RootPlacement()
{
    int maps = 0;
    var original = PairSchema().CreateFieldCatalog(new("pair"))
        .WithComparer(Ref("pair", "auto:m:A"), new Modulo());
    var extra = FieldSchema<int>.Define(f => f.Scalar(new("Double"), x => x * 2))
        .CreateFieldCatalog(new("extra")).WithComparer(Ref("extra", "auto:m:Double"), new Modulo());
    var catalog = original.Extend(extra, x => { maps++; return x.A; });
    var values = catalog.Prepare(Select("pair", "auto:m:B")).Read(new(1, 2));
    Check.Equal(1, values.Count());
    Check.Equal(0, maps, "元の項目だけなら追加mapperを呼ばない");
    var full = catalog.InspectStructure(new(1, 2));
    Check.Sequence(new[] { 1, 2, 2 }, Ints(full));
    _ = Ints(full);
    Check.Equal(1, maps, "同じ評価内で追加mapperを共有");
    Check.False(catalog.CompareStructure(new(1, 2), new(11, 2)).HasChanges);
    int sourceMaps = 0;
    var mapped = catalog.MapSource<Box>(x => { sourceMaps++; return x.Value; });
    var compare = mapped.CompareStructure(new(new(1, 2)), new(new(11, 2)));
    Check.Equal(0, sourceMaps);
    Check.False(compare.HasChanges);
    Check.Equal(2, sourceMaps);
    _ = new Result(compare).RenderMarkdown();
    Check.Equal(2, sourceMaps);
}

static void ElementPlacement()
{
    var baseCatalog = BatchSchema().CreateFieldCatalog(new("batch"));
    var scope = Ref("batch", "auto:m:Rows");
    int maps = 0;
    var extra = FieldSchema<Row>.Define(f => f.Scalar(new("Ten"), x => x.Value * 10))
        .CreateFieldCatalog(new("extra"));
    var catalog = baseCatalog.Extend<Row, Row>(scope, extra, x => { maps++; return x; });
    var input = new Batch([new("a", 1), new("b", 2)]);
    var originalOnly = catalog.Prepare(Select("batch", "auto:m:Rows/e/m:Value", ElementSelector.All(scope)));
    Check.Equal(2, originalOnly.Read(input).Count());
    Check.Equal(0, maps);
    var selected = catalog.Prepare(Select("extra", "auto:m:Ten", ElementSelector.ByKey(scope, "B")));
    Check.Equal(20, (int)((FieldValue.Present)selected.Read(input).Single()).Scalar.Value!);
    Check.Equal(1, maps);
    var full = catalog.InspectStructure(input);
    Check.Sequence(new[] { 1, 10, 2, 20 }, Ints(full));
    _ = Ints(full);
    Check.Equal(3, maps);
    Check.False(catalog.CompareStructure(input, new([new("a", 1), new("b", 2)])).HasChanges);
}

static void DirectPlacement()
{
    var child = PairSchema();
    var schema = FieldSchema<Optional>.Define(f => f.Group(new("Group"), x => x.Group!, child));
    var original = schema.CreateFieldCatalog(new("host"));
    int calls = 0;
    var catalog = original.Extend(Ref("host", "auto:m:Group"), new("extra"),
        f => f.Scalar(new("Sum"), x => { calls++; return x.Group!.A + x.Group.B; }));
    Check.Sequence(new[] { 2, 3, 5 }, Ints(catalog.InspectStructure(new(new(2, 3)))));
    Check.Equal(1, calls);
    Check.True(catalog.Prepare(Select("extra", "Sum")).Read(new(null)).Single() is FieldValue.NullAncestor);
    _ = catalog.InspectStructure(new(null)).EnumerateScalars().ToArray();
    Check.Equal(1, calls, "null親を追加mapperで再生しない");
    Check.Equal(2, original.GetDescendants(Ref("host", "auto:m:Group")).Count());
}

static void RecursiveAdditions()
{
    var original = TreeSchema().CreateFieldCatalog(new("tree"));
    var catalog = original.Extend<Tree>(new("extra"), f => f.Scalar(new("Double"), x => x.Value * 2));
    Check.True(catalog.IsRecursive);
    var extra = catalog.GetDescendants(maxDepth: 5).Where(f => f.Reference.CatalogId.Value == "extra").ToArray();
    Check.True(extra.Length >= 2);
    Check.False(original.GetDescendants(maxDepth: 5).Any(f => f.Reference.CatalogId.Value == "extra"));
    Check.Sequence(new[] { 3, 6, 1, 2 }, Ints(catalog.InspectStructure(new("root", 1, [new("child", 3, [])]))));
    Check.Equal(2, catalog.ExportStructure(t => t.FullName!).Version);
}

static void GroupPlacement()
{
    var schema = FieldSchema<Optional>.Define(f => f.Group(new("Group"), x => x.Group!, PairSchema()));
    var original = schema.CreateFieldCatalog(new("host"));
    int calls = 0;
    var extra = FieldSchema<Optional>.Define(f => f.Scalar(new("Sum"), x =>
    { calls++; return x.Group!.A + x.Group.B; })).CreateFieldCatalog(new("extra"));
    var parent = Ref("host", "auto:m:Group");
    var catalog = original.ExtendGroupCatalog(parent, extra);
    var sum = Ref("extra", "auto:m:Sum");
    Check.Equal(parent, catalog.GetParent(sum)!.Reference);
    Check.Sequence(new[] { 2, 3, 5 }, Ints(catalog.InspectStructure(new(new(2, 3)))));
    Check.Equal(1, calls);
    var selected = catalog.Prepare(new FieldSelection(sum));
    Check.Equal(7, (int)((FieldValue.Present)selected.Read(new(new(3, 4))).Single()).Scalar.Value!);
    Check.True(selected.Read(new(null)).Single() is FieldValue.NullAncestor);
    _ = catalog.InspectStructure(new(null)).EnumerateScalars().ToArray();
    Check.Equal(2, calls);
    Check.Equal(parent, catalog.ExportStructure(t => t.FullName!).Sources.Single(s => s.Id.Value == "extra").Parent);
    Check.Throws<ArgumentException>(() => catalog.ExtendGroupCatalog(parent, extra));
}

static void SelectedFailure()
{
    var schema = FieldSchema<Fault>.Define(f => { f.Scalar(new("A"), x => x.A); f.Scalar(new("Z"), x => x.Z); });
    var catalog = schema.CreateFieldCatalog(new("fault"));
    var selected = catalog.Prepare(Select("fault", "auto:m:A"), Select("fault", "auto:m:Z"));
    var input = new Fault();
    var result = selected.Evaluate(input);
    Check.Equal(1, (int)((FieldValue.Present)result.Values.First()).Scalar.Value!);
    Check.Equal(0, input.Failures);
    var error = Check.Throws<InvalidOperationException>(() => result.Values.ToArray());
    Check.Same(error, Check.Throws<InvalidOperationException>(() => Ints(result.Root())));
    Check.Same(error, Check.Throws<InvalidOperationException>(() => result.Values.ToArray()));
    Check.Equal(1, input.Failures);
}

static void FilterAndKeys()
{
    var catalog = BatchSchema().CreateFieldCatalog(new("batch"));
    var scope = Ref("batch", "auto:m:Rows");
    var value = Ref("batch", "auto:m:Rows/e/m:Value");
    var selected = catalog.Prepare(new FieldSelection(value, ElementSelector.Where<int>(scope, value, x => x >= 5)));
    var changes = selected.CompareStructure(new([new("a", 1)]), new([new("A", 9)])).Changes.ToArray();
    Check.Equal(1, changes.Length);
    Check.True(changes[0] is Change.Modified, "一方の条件一致でも左右の対応を保持");
    var saved = catalog.Prepare(new FieldSelection(value, ElementSelector.ByKey(scope, "A"))).Export();
    Check.Equal(7, (int)((FieldValue.Present)catalog.Restore(saved).Read(new([new("a", 7)])).Single()).Scalar.Value!);
}

static void BatchOverlaps()
{
    var catalog = BatchSchema().CreateFieldCatalog(new("batch"));
    var scope = Ref("batch", "auto:m:Rows");
    var value = Ref("batch", "auto:m:Rows/e/m:Value");
    FieldSelection Key(string id) => new(value, ElementSelector.ByKey(scope, id));
    var requests = Enumerable.Range(0, 128).Select(i => Key("K" + i)).ToArray();
    var saved = catalog.Prepare(requests).Export();
    var input = new Batch(Enumerable.Range(0, 128).Reverse().Select(i => new Row("K" + i, i)).ToArray());
    Check.Sequence(Enumerable.Range(0, 128),
        catalog.Restore(saved).Read(input).Cast<FieldValue.Present>().Select(v => (int)v.Scalar.Value!));
    Check.Throws<ArgumentException>(() => catalog.Prepare([.. requests, Key("K0")]));

    // 不明な参照を除いた後も、重複を報告する位置は元の指定順に対応する。
    var invalid = saved.Selections.ToArray();
    invalid[0] = new(Ref("batch", "retired"), []);
    invalid[32] = invalid[1];
    invalid[127] = invalid[1];
    var error = Check.Throws<FieldSelectionRestoreException>(() => catalog.Restore(new(saved.Version, invalid)));
    Check.Sequence<int?>([0, 32, 127], error.Errors.Select(e => e.SelectionIndex));

    // K0 と k0 は入力に一致する明細がある場合だけ、同じ値を指す。
    var aliases = catalog.Prepare([.. requests, Key("k0")]);
    Check.True(aliases.Read(new([])).All(x => x is FieldValue.Missing));
    Check.Throws<ArgumentException>(() => aliases.Read(input).ToArray());
    Check.Throws<ArgumentException>(() => catalog.Prepare([.. requests, new(value, ElementSelector.All(scope))]));

    var sequence = ReflectionSchema.CreateFieldCatalog<int[]>(new("sequence"));
    var positions = Enumerable.Range(0, 16).Select(i =>
        Select("sequence", "auto:e", ElementSelector.ByIndex(Ref("sequence", "auto:"), i))).ToArray();
    var indexed = sequence.Prepare(positions).Export();
    var duplicate = new FieldSelectionSnapshot(indexed.Version, [.. indexed.Selections, indexed.Selections[7]]);
    var failure = Check.Throws<FieldSelectionRestoreException>(() => sequence.Restore(duplicate));
    Check.Equal<int?>(16, failure.Errors.Single().SelectionIndex);

    // 同じ瞬間でも時差を区別できる独自キーを、既定の等価性でまとめない。
    var times = ReflectionSchema.CreateFieldCatalog<HashSet<DateTimeOffset>>(new("times"));
    var offsets = Enumerable.Range(0, 3).Select(i => DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(i)));
    var byOffset = offsets.Select(time =>
        Select("times", "auto:e", ElementSelector.ByKey(Ref("times", "auto:"), time))).ToArray();
    _ = times.Prepare(byOffset);

    var tree = TreeSchema().CreateFieldCatalog(new("tree"));
    var parent = Ref("tree", "auto:m:Children");
    var children = Ref("tree", "auto:m:Children/e/m:Children");
    FieldSelection Leaf(string key, ElementSelector child) => Select("tree",
        "auto:m:Children/e/m:Children/e/m:Value", ElementSelector.ByKey(parent, key), child);
    var leaf = ElementSelector.ByKey(children, "leaf");
    var other = ElementSelector.ByKey(children, "other");
    _ = tree.Prepare(Leaf("a", leaf), Leaf("b", leaf), Leaf("a", other));
    Check.Throws<ArgumentException>(() => tree.Prepare(Leaf("a", leaf), Leaf("b", leaf), Leaf("a", ElementSelector.All(children))));
}

static void OriginOwnership()
{
    var catalog = PairSchema().CreateFieldCatalog(new("pair"));
    var clone = new FieldCatalog<Pair>(catalog);
    Check.True(catalog.SharesDefinitionsWith(clone));
    var selected = catalog.Prepare(Select("pair", "auto:m:A"));
    var change = selected.CompareStructure(new(1, 2), new(3, 2)).Changes.Single();
    Check.True(catalog.TryGetField(change, out var field));
    Check.Equal(Ref("pair", "auto:m:A"), field!.Reference);
    Check.False(clone.TryGetField(change, out _));
    _ = catalog.Prepare(Select("pair", "auto:m:B")).Read(new(1, 2)).ToArray();
    var foreign = clone.Prepare(Select("pair", "auto:m:B")).CompareStructure(new(1, 2), new(1, 3)).Changes.Single();
    Check.True(catalog.TryGetField(change, out _), "後続Selectで既存結果の所有者を変えない");
    Check.False(catalog.TryGetField(foreign, out _));
    Check.True(clone.TryGetField(foreign, out _));
    Check.False(catalog.TryGetField(catalog.CompareStructure(new(1, 2), new(3, 2)).Changes.Single(), out _));
}

static void StructureRoundTrip()
{
    var original = TreeSchema().CreateFieldCatalog(new("tree"));
    var extra = PairSchema().CreateFieldCatalog(new("extra"));
    var catalog = original.Extend(extra, _ => new Pair(1, 2));
    var first = catalog.ExportStructure(t => t.FullName!);
    var second = catalog.ExportStructure(t => t.FullName!);
    Check.True(first.Sources.Sum(s => s.Nodes.Length) < 16, "再帰定義を有限グラフとして保存");
    Check.Equal(0, first.CompareStructure(second).Count);
    var differences = original.ExportStructure(t => t.FullName!).CompareStructure(first);
    Check.True(differences.Count >= 2);
    Check.True(differences.All(d => d.Reference.CatalogId.Value == "extra"));
}

static void MapKeysOnly()
{
    var catalog = ReflectionSchema.CreateFieldCatalog<Dictionary<string, Poison>>(new("map"));
    var scope = Ref("map", "auto:");
    var selected = catalog.Prepare(Select("map", "auto:k", ElementSelector.All(scope)));
    var value = new Poison();
    var left = new Dictionary<string, Poison>(StringComparer.OrdinalIgnoreCase) { ["a"] = value };
    var right = new Dictionary<string, Poison>(StringComparer.OrdinalIgnoreCase) { ["A"] = value };
    Check.Equal("a", ((FieldValue.Present)selected.Read(left).Single()).Scalar.Value);
    Check.False(selected.CompareStructure(left, right).HasChanges);
    Check.Equal(0, value.Calls);
}

static void RootShapes()
{
    var scalar = ReflectionSchema.CreateFieldCatalog<int>(new("scalar"));
    Check.Equal(7, ((FieldValue.Present)scalar.Prepare(Select("scalar", "auto:")).Read(7).Single()).Scalar.Value);
    var sequence = ReflectionSchema.CreateFieldCatalog<int[]>(new("sequence"));
    var scope = Ref("sequence", "auto:");
    var selected = sequence.Prepare(Select("sequence", "auto:e", ElementSelector.ByIndex(scope, 1)));
    Check.Equal(20, ((FieldValue.Present)selected.Read([10, 20]).Single()).Scalar.Value);
    Check.True(selected.Read([10]).Single() is FieldValue.Missing);
    var set = ReflectionSchema.CreateFieldCatalog<HashSet<string>>(new("set"));
    var found = set.Prepare(Select("set", "auto:e", ElementSelector.ByKey(Ref("set", "auto:"), "A")))
        .Read(new(StringComparer.OrdinalIgnoreCase) { "a" }).Single();
    Check.Equal("a", ((FieldValue.Present)found).Scalar.Value);
}

static void RectangularCoordinates()
{
    var catalog = ReflectionSchema.CreateFieldCatalog<int[,]>(new("matrix"));
    var scope = catalog.GetDescendants().Single(f => f.Repetition?.Kind == GroupKind.Map).Reference;
    var value = catalog.GetChildren(scope).Single(f => f.ValueType == typeof(int)).Reference;
    var selected = catalog.Prepare(new FieldSelection(value, ElementSelector.ByCoordinate(scope, 2, 4)));
    var input = (int[,])Array.CreateInstance(typeof(int), [2, 2], [2, 4]);
    input[2, 4] = 42;
    var restored = catalog.Restore(selected.Export());
    Check.Equal(42, ((FieldValue.Present)restored.Read(input).Single()).Scalar.Value);
}

static void DeepSelectionLimit()
{
    var catalog = TreeSchema().CreateFieldCatalog(new("tree"));
    var rows = new List<ElementSelector>();
    string path = "auto:";
    for (int i = 0; i < 129; i++)
    {
        path += "m:Children";
        rows.Add(ElementSelector.ByKey(Ref("tree", path), "child"));
        path += "/e/";
    }
    var field = Ref("tree", path + "m:Value");
    Check.True(catalog.TryGetField(field, out _), "宣言グラフでは任意の深さを探索できる");
    Check.Throws<ArgumentException>(() => catalog.Prepare(new FieldSelection(field, rows.ToArray())));
}

internal sealed record Pair(int A, int B);
internal sealed record Twins(Pair Left, Pair Right);
internal sealed record Link(int Value, Link? Child);
internal sealed record Tree(string Id, int Value, IReadOnlyList<Tree> Children);
internal sealed record Row(string Id, int Value);
internal sealed record Batch(IReadOnlyList<Row> Rows);
internal sealed record Optional(Pair? Group);
internal sealed record Box(Pair Value);
internal sealed class Counter(int count)
{
    internal int[] Reads { get; } = new int[count];
    internal int Read(int index) { Reads[index]++; return index; }
}
internal sealed class Fault
{
    internal int Failures;
    internal int A => 1;
    internal int Z { get { Failures++; throw new InvalidOperationException("shared failure"); } }
}
internal sealed class Poison
{
    internal int Calls;
    public int Value { get { Calls++; throw new InvalidOperationException("unselected map value"); } }
}
internal sealed class Modulo : IEqualityComparer<int>
{
    public bool Equals(int x, int y) => x % 10 == y % 10;
    public int GetHashCode(int x) => x % 10;
}
internal static class Check
{
    internal static void True(bool value, string? message = null)
    { if (!value) throw new Exception(message ?? "Expected true."); }
    internal static void False(bool value, string? message = null) => True(!value, message ?? "Expected false.");
    internal static void Equal<T>(T expected, T actual, string? message = null)
    { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception(message ?? $"Expected {expected}; actual {actual}."); }
    internal static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    { if (!expected.SequenceEqual(actual)) throw new Exception($"Expected [{string.Join(",", expected)}]; actual [{string.Join(",", actual)}]."); }
    internal static void Same(object first, object second) => True(ReferenceEquals(first, second), "Expected the same instance.");
    internal static T Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T error) { return error; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
