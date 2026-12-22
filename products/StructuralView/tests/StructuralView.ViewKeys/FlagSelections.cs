using System.Globalization;
using Immutive.StructuralView;

namespace Dispatch;

[Flags]
internal enum Options : byte
{
    [StructureDisplayName("None")] None = 0,
    [StructureDisplayName("Tracking")] Track = 1,
    [StructureDisplayName("Second name")] Alias = Track,
    [StructureDisplayName("Cooling")] Cool = 2,
    [StructureDisplayName("Bundle")] Both = Track | Cool,
    Express = 4
}

internal enum Zone : byte { Local = 1, Remote = 2 }

[GenerateStructureSchema("delivery")]
internal sealed record Delivery(Options? Services, Zone Zone);

[GenerateStructureSchema("rates")]
internal sealed record Rates(IReadOnlyDictionary<Zone, int> Charges);

[GenerateStructureSchema("labels")]
internal sealed record Labels([property: StructureSchemaScalar] Options? Packed,
    IReadOnlyDictionary<Options, int> Prices, IReadOnlySet<Options> Packages);

[Flags] internal enum I8 : sbyte { All = -1 }
[Flags] internal enum U8 : byte { All = byte.MaxValue }
[Flags] internal enum I16 : short { All = -1 }
[Flags] internal enum U16 : ushort { All = ushort.MaxValue }
[Flags] internal enum I32 : int { All = -1 }
[Flags] internal enum U32 : uint { All = uint.MaxValue }
[Flags] internal enum I64 : long { All = -1 }
[Flags] internal enum U64 : ulong { All = ulong.MaxValue }

[GenerateStructureSchema("widths")]
internal sealed record Widths(I8 A, U8 B, I16 C, U16 D, I32 E, U32 F, I64 G, U64 H);

internal static class FlagSelections
{
    internal static void Check()
    {
        var source = Delivery.StructureSchema;
        var fields = Delivery.StructureFields;
        var all = source.Select(fields.Services.All(), fields.Zone);
        var json = all.SaveSelection();
        var parts = all.ExportSelection();
        var manual = StructureSchema.Define<Delivery>("delivery", b =>
        {
            b.Flags("Services", x => x.Services);
            b.Scalar("Zone", x => x.Zone);
        });
        var cooling = source.Select(fields.Services.ByKey(Options.Cool));
        var unknown = source.Select(fields.Services.ByKey((Options)128)).SaveSelection();
        foreach (var schema in new[] { source, StructureSchema.From<Delivery>("delivery"), manual })
        {
            var before = new Delivery(Options.Both, (Zone)3);
            var after = before with { Services = Options.Alias | Options.Express };
            foreach (var view in new[] { schema.RestoreSelection(json), schema.RestoreSelectionParts(parts) })
            {
                // A named composite is two bits. An ordinary enum remains a single value.
                // 名前付きの複合値は 2 ビット。通常の列挙値は分解しない。
                Require(view.Read(before).Values.Select(v => v.Value).ToArray() is [Options.Track, Options.Cool, (Zone)3]);
                Require(view.Read(before with { Services = null }).Values.First().Status == StructureValueStatus.NullAncestor);
                Require(view.Read(before with { Services = 0 }).Values.Single().Value is (Zone)3);
                Require(!view.Compare(before, before with { Services = Options.Alias | Options.Cool }).HasChanges);
                var changes = view.Compare(before, after).Changes.ToArray();
                Require(changes is [{ Kind: StructureChangeKind.Removed, Before.Value: Options.Cool },
                                    { Kind: StructureChangeKind.Added, After.Value: Options.Express }]);
            }
            var bits = schema.GetRepeat<Options>("Services");
            Require(schema.Compare(before, before with { Services = null }).Changes.Single().Kind ==
                StructureChangeKind.Modified);
            Require(schema.Compare(before, before with { Services = 0 }).Changes.Count() == 2);
            var one = schema.Select(bits.Key(Options.Cool));
            Require(one.Read(before).Values.Single().Value is Options.Cool);
            Require(one.Read(after).Values.Single().Status == StructureValueStatus.Missing);
            Require(schema.Select(bits.Key(Options.Both)).Read(before).Values.Single().Status == StructureValueStatus.Missing);
            Require(one.SaveSelection() == cooling.SaveSelection());
            Require(schema.RestoreSelection(cooling.SaveSelection()).Read(before).Values.Single().Value is Options.Cool);
            Require(schema.RestoreSelectionParts(cooling.ExportSelection()).Read(after).Values.Single().Status == StructureValueStatus.Missing);
            Require(schema.RestoreSelection(unknown).Read(new((Options)128, Zone.Local)).Values.Single().Value is (Options)128);
        }
        Require(source.Select(fields.Services.ByKey(Options.Alias)).SaveSelection() ==
            source.Select(fields.Services.ByKey(Options.Track)).SaveSelection());
        try
        {
            source.Select(fields.Services.ByKey(Options.Track), fields.Services.ByKey(Options.Alias));
            throw new InvalidOperationException("Duplicate bit selection was accepted.");
        }
        catch (ArgumentException error) when (error.ParamName == "selections") { }
        CheckKeys(cooling.ExportSelection());
        CheckLabels();
        CheckWidths();
        UseCase.Verified(46);
    }

    private static void CheckKeys(StructureSelectionParts saved)
    {
        var schema = Rates.StructureSchema;
        var remote = schema.Select(Rates.StructureFields.Charges.ByKey(Zone.Remote));
        var rates = new Rates(new Dictionary<Zone, int> { [Zone.Remote] = 5 });
        Require(StructureSchema.From<Rates>("rates").RestoreSelection(remote.SaveSelection())
            .Read(rates).Values.Single().Value is 5);

        var field = saved.Fields.Single();
        var element = field.Elements.Single();
        var token = element.Key!;
        var other = remote.ExportSelection().Fields.Single().Elements.Single().Key!;
        // A different enum with the same width and number must not bind to this field.
        // 同じ幅・同じ値でも別の列挙型の指定は受け付けない。
        Require(token.Payload == "2" && other.Payload == token.Payload && token.CodecId != other.CodecId);
        RejectKey(other);
        RejectKey(token with { CodecId = "uint8" });
        RejectKey(token with { Version = 2 });
        Require(token.CodecId.StartsWith("enum-uint8-", StringComparison.Ordinal));
        var first = GenericToken<Nested<int[]>.Code>();
        var second = GenericToken<Nested<long[]>.Code>();
        Require(first.Payload == second.Payload && first.CodecId != second.CodecId);
        RejectKey(token with { CodecId = token.CodecId.Replace("uint8", "uint16", StringComparison.Ordinal) });
        RejectKey(token with { CodecId = token.CodecId.Replace("uint8", "int8", StringComparison.Ordinal) });
        foreach (string bad in new[] { "02", "-1", "+2", "256", "Cool", "2\0", " 2", "" })
            RejectKey(token with { Payload = bad });

        void RejectKey(StructureSelectionKey invalid)
        {
            var wrong = new StructureSelectionField(field.SchemaId, field.FieldId, [element with { Key = invalid }]);
            // Check just one field so that a duplicate key cannot hide an accepted token.
            // 重複エラーで誤受理を見逃さないように、一件だけ復元する。
            var schema = Delivery.StructureSchema;
            var json = System.Text.Json.Nodes.JsonNode.Parse(schema.RestoreSelectionParts(saved).SaveSelection())!;
            var key = json["selection"]!["selections"]![0]!["elementSelectors"]![0]!["key"]!;
            key["codecId"] = invalid.CodecId;
            key["version"] = invalid.Version;
            key["payload"] = invalid.Payload;
            ExpectError(() => schema.RestoreSelection(json.ToJsonString()));
            ExpectError(() => schema.RestoreSelectionParts(new(saved.Version, saved.SchemaId, [wrong])));
        }

        static void ExpectError(Action restore)
        {
            try { restore(); }
            catch (StructureSelectionRestoreException error) when (error.Errors.Single().SelectionIndex == 0) { return; }
            throw new InvalidOperationException("An incompatible enum key was accepted.");
        }
    }

    private static class Nested<T>
    {
        internal enum Code : byte { First = 0 }
    }

    private static StructureSelectionKey GenericToken<TKey>() where TKey : struct, Enum
    {
        var schema = StructureSchema.Define<Dictionary<TKey, int>>("rates", b =>
            b.DictionaryValues<Dictionary<TKey, int>, TKey, int>("Items", d => d));
        var selected = schema.Select(schema.GetRepeat<int>("Items").Key(default(TKey)));
        var parts = selected.ExportSelection();
        Require(schema.RestoreSelectionParts(parts).SaveSelection() == selected.SaveSelection());
        return parts.Fields.Single().Elements.Single().Key!;
    }

    private static void CheckLabels()
    {
        // The composite stays one dictionary key, even though its label lists two bits.
        // 表示名が 2 ビット分でも辞書のキーは一つ。
        var labels = new Labels(Options.Both, new Dictionary<Options, int> { [Options.Both] = 10 },
            new HashSet<Options> { Options.Both });
        var fields = Labels.StructureFields;
        var schema = Labels.StructureSchema;
        var pair = schema.Select(fields.Prices.ByKey(Options.Both), fields.Packages.ByKey(Options.Both).All());
        Require(pair.Read(labels).Values.Select(v => v.Value).ToArray() is [10, Options.Track, Options.Cool]);
        foreach (var current in new[] { schema, StructureSchema.From<Labels>("labels") })
        {
            Require(current.RestoreSelection(pair.SaveSelection()).Read(labels).Values.Select(v => v.Value)
                .ToArray() is [10, Options.Track, Options.Cool]);
            var selected = current.RestoreSelection(schema.Select(fields.Packed).SaveSelection());
            Require(selected.Compare(labels, labels with { Packed = null }).Changes.Single().Kind ==
                StructureChangeKind.Modified);
            foreach (var name in new[] { "en-US", "de-DE" })
            {
                var culture = CultureInfo.GetCultureInfo(name);
                var style = new StructureStyle { Culture = culture, UICulture = culture };
                var expected = "Tracking" + culture.TextInfo.ListSeparator + " Cooling";
                var values = current.Read(labels).ForDisplay(style).Values.ToArray();
                Require(selected.Read(labels with { Packed = 0 }).ForDisplay(style).Values.Single().Text == "None");
                Require(selected.Read(labels with { Packed = (Options)128 }).ForDisplay(style).Values.Single().Text == "128");
                Require(values.Single(v => v.GetSourcePath()[0].MemberId == "Packed").Text == expected);
                Require(values.Single(v => v.GetSourcePath()[0].MemberId == "Prices").DisplayPath.Contains(expected, StringComparison.Ordinal));
                Require(values.Count(v => v.GetSourcePath()[0].MemberId == "Packages" && v.DisplayPath.Contains(expected, StringComparison.Ordinal)) == 2);
            }
        }
    }

    private static void CheckWidths()
    {
        var full = new Widths(I8.All, U8.All, I16.All, U16.All, I32.All, U32.All, I64.All, U64.All);
        var empty = new Widths(0, 0, 0, 0, 0, 0, 0, 0);
        var fields = Widths.StructureFields;
        var highest = Widths.StructureSchema.Select(
            fields.A.ByKey((I8)sbyte.MinValue), fields.B.ByKey((U8)128),
            fields.C.ByKey((I16)short.MinValue), fields.D.ByKey((U16)32768),
            fields.E.ByKey((I32)int.MinValue), fields.F.ByKey((U32)(1u << 31)),
            fields.G.ByKey((I64)long.MinValue), fields.H.ByKey((U64)(1ul << 63)));
        var invariant = highest.SaveSelection();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            custom.NumberFormat.NegativeSign = "minus";
            CultureInfo.CurrentCulture = custom;
            Require(highest.SaveSelection() == invariant);
            Require(Widths.StructureSchema.RestoreSelection(invariant).Read(full).Values.Count() == 8);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        var max = Widths.StructureSchema.Select(fields.H.ByKey(U64.All));
        Require(max.ExportSelection().Fields.Single().Elements.Single().Key!.Payload == "18446744073709551615");
        foreach (var schema in new[] { Widths.StructureSchema, StructureSchema.From<Widths>("widths") })
        {
            // Sign extension must never create additional keys.
            // 符号拡張により宣言幅の外にキーが増えないことを確認する。
            int[] widths = [8, 8, 16, 16, 32, 32, 64, 64];
            var groups = schema.Read(full).Values.GroupBy(v => v.Path[0].MemberId).OrderBy(g => g.Key).ToArray();
            Require(groups.Select(g => g.Count()).SequenceEqual(widths));
            foreach (var group in groups)
            {
                var index = 0;
                foreach (var value in group)
                {
                    var bit = 1UL << index++;
                    Require(Equals(value.Value, value.Path[^1].Key));
                    Require(Equals(value.Value, Enum.ToObject(value.Value!.GetType(), bit)));
                }
            }
            var bits = schema.RestoreSelection(highest.SaveSelection()).Read(full).Values;
            Require(bits.Select(v => v.Value).SequenceEqual(groups.Select(g => g.Last().Value)));
            Require(schema.RestoreSelectionParts(max.ExportSelection()).Read(full).Values.Single().Status ==
                StructureValueStatus.Missing);
            var changes = schema.Compare(full, empty).Changes.ToArray();
            Require(changes.Length == widths.Sum() && changes.All(c => c.Kind == StructureChangeKind.Removed));
        }
    }

    private static void Require(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? test = null)
    {
        if (!ok) throw new InvalidOperationException(test);
    }
}
