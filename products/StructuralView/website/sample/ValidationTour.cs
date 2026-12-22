#if VALIDATION
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.StructuralView;

namespace Basics;

// <snippet validationModel>
[GenerateStructureSchema("score")]
public sealed record Score(
    [property: Range(0, 100)] int Points);
// </snippet>

// <snippet validationWindow>
[GenerateStructureSchema("hours")]
public sealed partial record HourRange(
    [property: Range(0, 23)] int Start,
    [property: Range(1, 24)] int End)
{
    [StructureRule(nameof(Start), nameof(End),
        Code = "Order", ErrorMessage = "Start must precede end.")]
    private static bool Ordered(int start, int end) => start < end;

    [StructureRule(nameof(End), Warning = true,
        ErrorMessage = "Check the late finish.")]
    private static bool RegularHours(int end) => end <= 20;
}
// </snippet>

// <snippet validationExternal>
[GenerateStructureSchema("entry")]
public sealed record Entry(string Name) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Name == "system")
            yield return new ValidationResult("Reserved name", [nameof(Name)]);
    }
}
// </snippet>

internal static class ValidationTour
{
    internal static void Run(TextWriter? output = null)
    {
        // <snippet validationCheck>
        var score = new Score(101);
        StructureValidationResult result = Score.StructureSchema.Validate(score);
        var valid = result.IsValid;
        var errors = result.Issues.Where(i => !i.Warning).ToArray();
        // </snippet>
        if (valid || errors is not [{ Code: "RangeAttribute", Targets: ["$/Points"] }] ||
            !Score.StructureSchema.Validate(score with { Points = 100 }).IsValid)
            throw new InvalidOperationException("Expected 101 to fail and 100 to pass.");
        output?.WriteLine($"101: {errors[0].Code} {errors[0].Targets[0]}");

        // <snippet validationPaths>
        var schema = HourRange.StructureSchema;
        var hours = new HourRange(18, 9);
        var order = schema.Validate(hours).Issues.Single();
        var affected = schema.Read(hours).Values
            .Where(v => order.Paths.Contains(v.Path))
            .ToDictionary(v => v.Path.LastSegment!.MemberId!, v => v.Value);
        var late = schema.Validate(new HourRange(9, 21));
        // </snippet>
        if (order.Code != "Order" || order.Warning || affected["Start"] is not 18 || affected["End"] is not 9 ||
            order.Targets is not ["$/Start", "$/End"] || !late.IsValid ||
            late.Issues is not [{ Code: "RegularHours", Warning: true }])
            throw new InvalidOperationException("Expected two targets for one error and a separate warning.");
        output?.WriteLine($"{order.Code}: {string.Join(", ", order.Targets)}");
        output?.WriteLine($"21: {late.Issues[0].Code} (warning)");

        // <snippet validationMessages>
        var ja = CultureInfo.GetCultureInfo("ja");
        var en = CultureInfo.GetCultureInfo("en");
        var japanese = order.GetMessage(ja);
        var english = order.GetMessage(en);
        var missing = schema.GetMissingTranslations(ja, includeValidation: true);
        // </snippet>
        if (japanese != "開始時刻は終了時刻より前にしてください。" ||
            english != "Start must precede end." || missing.Count != 0 ||
            schema.Validate(new HourRange(-1, 9)).Issues.Single().GetMessage(ja) !=
                "開始時刻は0〜23の範囲で指定してください。" ||
            schema.Validate(new HourRange(10, 25)).Issues.Single(i => !i.Warning).GetMessage(en) !=
                "End must be an hour between 1 and 24." ||
            errors[0].GetMessage(en) != "Points must be between 0 and 100.")
            throw new InvalidOperationException("Check the Japanese and default validation resources.");
        output?.WriteLine(japanese);
        output?.WriteLine(english);

        // <snippet validationReflection>
        var reflected = schema.Validate(hours, useGeneratedRules: false);
        var reserved = Entry.StructureSchema.Validate(new Entry("system"));
        // </snippet>
        if (!reflected.Issues.Single().Paths.SequenceEqual(order.Paths) ||
            reserved.Issues is not [{ Code: "IValidatableObject", Targets: ["$/Name"] }])
            throw new InvalidOperationException("Expected the same paths and a targeted object rule.");

        // <snippet validationManual>
        var external = new StructureViolation("Duplicate", "Already registered.",
            ["$/Name"], Warning: false);
        var hasLocation = external.Paths.Count > 0;
        // </snippet>
        if (hasLocation || !external.Targets.SequenceEqual(reserved.Issues.Single().Targets))
            throw new InvalidOperationException("Equal diagnostic text does not establish a typed path.");
    }
}
#endif
