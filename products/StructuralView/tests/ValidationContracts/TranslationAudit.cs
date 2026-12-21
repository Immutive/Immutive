using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

namespace ValidationContracts;

internal static class TranslationAudit
{
    internal static void Run()
    {
        var ja = CultureInfo.GetCultureInfo("ja");
        var range = new StructureResourceKey(typeof(Times), "Window_Start_Range");
        var single = StructureSchema.From<Window>("window");
        Require(single.GetMissingTranslations(ja).Count == 0);
        Require(single.GetMissingTranslations(ja, includeValidation: false).Count == 0);
        Require(single.GetMissingTranslations(ja, includeValidation: true).SequenceEqual([range]));
        Require(single.GetMissingTranslations(ja, true, range).SequenceEqual([range]));
        Require(single.GetMissingTranslations(CultureInfo.GetCultureInfo("ja-JP"), true)
            .Contains(new(typeof(Times), "Window_Short")));

        var custom = new StructureResourceKey(typeof(Common), "Order_Hold");
        Require(single.GetMissingTranslations(ja, true, custom).Contains(custom));
        Require(StructureSchema.From<Nickname>("nick").GetMissingTranslations(ja, true)
            .Contains(new(typeof(Common), "Nickname_Name_Required")));

        var en = CultureInfo.GetCultureInfo("en-US");
        var tracking = new StructureResourceKey(typeof(Times), "TrackingLimit");
        var origin = new StructureResourceKey(typeof(Times), "Parcel_From_StringLength");
        foreach (bool generated in new[] { true, false })
        {
            var parcel = generated ? Parcel.StructureSchema : StructureSchema.From<Parcel>("parcel");
            var issues = parcel.Validate(new("Osaka", "Osaka", "12345"), useGeneratedRules: generated).Issues;
            var from = issues.Single(i => i.Targets is ["$/From"]);
            var to = issues.Single(i => i.Code == "StringLengthAttribute" && i.Targets is ["$/To"]);
            var warning = issues.Single(i => i.Warning && i.Code == "Short");
            var route = issues.Single(i => i.Code == "Route");
            Require(from.GetMessage(en) == "Enter a 3-letter origin code" && to.GetMessage(en) == "Destination allows 3 letters");
            Require(from.GetMessage(ja) == "Enter a 3-letter origin code");
            Require(parcel.GetMissingTranslations(ja, true).Contains(origin));
            Require(to.GetMessage(ja) == "配送先は3文字まで");
            Require(warning.GetMessage(en) == "Use a destination code" && warning.GetMessage(ja) == "略称を使ってください");
            Require(route.GetMessage(en) == "Choose different ports" && route.GetMessage(ja) == "発送地と配送先が同じです");
            Require(issues.Single(i => i.Targets is ["$/Tracking"]).GetMessage(ja) == "Maximum 4 digits");

            // Neither a shared template nor a parent translation satisfies the exact-key audit.
            // 表示後も共通訳や親言語で固有キーの不足を隠さない。
            var missing = parcel.GetMissingTranslations(ja, true);
            Require(missing.Count == 2 && missing.Contains(tracking));
            var required = parcel.GetMissingTranslations(ja, true, origin);
            Require(required.Count == 2 && required.Contains(origin) && required.Contains(tracking));
        }

        foreach (var schema in new[] { Order.StructureSchema, StructureSchema.From<Order>("order") })
        {
            var all = schema.GetMissingTranslations(ja, includeValidation: true);
            // The same definition occurs in Period and Rows[].Period.
            // Period と Rows[].Period の不足は一件だけ報告する。
            Require(all.Count(k => k == range) == 1);
            Require(all.Contains(new(typeof(Common), "Order_Name_StringLength")));
            Require(!all.Any(k => k.Key is "Order_Name_Required" or "Window_InvalidRange" or "Window_Short"));
        }

        var recursive = StructureSchema.From<Branch>("branch").GetMissingTranslations(ja, true);
        Require(recursive.Count(k => k == new StructureResourceKey(typeof(Times), "StockLimit")) == 1);
        Require(!recursive.Any(k => k.Key is "Branch_Stock_Range" or "Branch_Hidden_Required"));
        Require(recursive.Contains(new(typeof(Common), "Branch_Restock")));
        Require(recursive.Contains(new(typeof(Common), "Branch_CustomValidation")));
        var manual = StructureSchema.Define<Branch>("partial", b =>
            b.Scalar(nameof(Branch.Next), x => x.Next));
        Require(!manual.GetMissingTranslations(ja, true).Any(k => k.Key == "StockLimit"));

        static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? check = null)
        {
            if (!condition) throw new InvalidOperationException($"Validation translation audit failed: {check}");
        }
    }
}

[GenerateStructureSchema("parcel"), StructureDisplayResource(typeof(Times))]
internal sealed partial record Parcel(
    [property: StringLength(3)] string From,
    [property: StringLength(3)] string To,
    [property: StringLength(4, ErrorMessageResourceType = typeof(Times), ErrorMessageResourceName = nameof(Times.TrackingLimit))] string Tracking)
{
    [StructureRule(nameof(To), Warning = true)]
    private static bool Short(string to) => to.Length <= 3;

    [StructureRule(nameof(From), nameof(To))]
    private static bool Route(string from, string to) => from != to;
}

[CustomValidation(typeof(Branch), nameof(Branch.Check))]
internal sealed class Branch
{
    [Range(1, 9, ErrorMessageResourceType = typeof(Times), ErrorMessageResourceName = "StockLimit")]
    public int Stock => throw new InvalidOperationException("The audit must not read a model.");

    [StructureSchemaIgnore, Required]
    public string Hidden => "";
    public Branch[] Next => [];

    public static ValidationResult? Check(Branch branch) => throw new InvalidOperationException("The audit must not validate.");

    [StructureRule(nameof(Stock), Warning = true)]
    private static bool Restock(int stock) => throw new InvalidOperationException("The audit must not run a rule.");
}
