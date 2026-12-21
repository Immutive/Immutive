using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using InvariantsEditingContracts;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static (bool Success, int Value) ParseMinutes(string text) =>
    TimeSpan.TryParseExact(text, @"hh\:mm", CultureInfo.InvariantCulture, out var time)
        ? (true, (int)time.TotalMinutes) : (false, 0);

var original = DeliveryWindow.Create(10, 20);
var schema = DeliveryWindow.StructureSchema;
var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
Check(!typeof(StructureSchema).Assembly.GetReferencedAssemblies().Any(a => a.Name == "Immutive.Invariants"),
    "The schema assembly must remain independent of invariants");
Check(typeof(Label).GetMethod("__SVValidate_NotEmpty", BindingFlags.Static | BindingFlags.NonPublic) != null,
    "An invariant alone must trigger validation generation");
foreach (bool generated in new[] { true, false })
{
    var current = generated ? schema : StructureSchema.From<DeliveryWindow>("window");
    DeliveryWindow.Calls = 0;
    Check(current.Validate(original, useGeneratedRules: generated).Issues.Count == 0 && DeliveryWindow.Calls == 1,
        "Run the invariant once on the valid snapshot");
    Check(current.Validate(DeliveryWindow.Create(10, 95), useGeneratedRules: generated).Issues is
        [{ Code: "Short", Warning: true }], "A warning does not prevent construction");
    Check(current.GetMissingTranslations(CultureInfo.GetCultureInfo("ja"), includeValidation: true).Count == 0 &&
        current.GetMissingTranslations(ja, includeValidation: true).Contains(new(typeof(Text), "DeliveryWindow_InvalidRange")),
        "Audit invariant translations without fallback");
}

int saves = 0;
Task<DeliveryWindow?> Save(DeliveryWindow value, CancellationToken token)
{
    saves++;
    return Task.FromResult<DeliveryWindow?>(value);
}

var edit = schema.BeginEdit(original);
edit.EnableHistory(4);
Check(edit.Fields.Start.SetInput("00:30", ParseMinutes) && edit.Fields.Start.Value == 30,
    "Validate the parsed number of minutes");
Check(!DeliveryWindow.TryCreate(30, 20, out _, out var failures) &&
    failures is [{ Code: "InvalidRange", Members: ["Start", "End"] }], "Domain member names");
Check(edit.Validation?.Issues is [{ Code: "InvalidRange", Targets: ["$/startsAt", "$/End"], Warning: false }] &&
    edit.Problems.Count == 2 && edit.Problems.Any(p => p.Target == edit.Fields.Start.Problem("").Target) &&
    edit.Problems.Any(p => p.Target == edit.Fields.End.Problem("").Target), "One issue on two schema targets");
Check(edit.Validation!.Issues.Single().GetMessage(ja) == "終了は開始より後に指定してください。" &&
    edit.Problems.All(p => p.GetMessage(en) == "End must follow start."), "Translate an existing issue");
Check(!edit.TryBuild(out var candidate, out var error) && candidate == null &&
    error is InvariantException { Violations: [{ Code: "InvalidRange", Members: ["Start", "End"] }] },
    "TryBuild preserves the factory's diagnostics");
DeliveryWindow.Calls = 0;
Check(!await edit.CommitAsync(Save) && DeliveryWindow.Calls == 1 &&
    !await edit.CommitConfirmedAsync(Save) && saves == 0 &&
    ReferenceEquals(edit.Original, original) && edit.Fields.Start.Value == 30 && edit.Fields.End.Value == 20,
    "Reject before construction, keep both inputs and the original");
Check(edit.Undo() && !edit.HasChanges && edit.Problems.Count == 0 &&
    edit.Redo() && edit.Validation?.Issues is [{ Code: "InvalidRange" }], "Undo and redo the invalid draft");
Check(edit.Fields.End.SetInput("00:40", ParseMinutes) && edit.Validation!.IsValid,
    "Clear both targets on correction");
DeliveryWindow.Calls = 0;
Check(await edit.CommitAsync(Save) && saves == 1 && DeliveryWindow.Calls == 2 &&
    edit.Original is { Start: 30, End: 40 } && original is { Start: 10, End: 20 } &&
    !edit.HasChanges && !edit.CanUndo && !edit.CanRedo, "One draft check, one factory check and one save");

edit.Fields.Start.Set(-1);
edit.Fields.End.Set(-2);
Check(edit.Validation?.Issues is [{ Code: "RangeAttribute", Targets: ["$/startsAt"] }, { Code: "InvalidRange" }] &&
    edit.Validation.Issues[0].GetMessage(ja) == "開始は0～100です。" &&
    !await edit.CommitConfirmedAsync(Save) && saves == 1, "Collect attribute and cross-member violations");
edit.Fields.Start.SetInput("-", ParseMinutes);
Check(edit.HasInvalidInput && edit.Validation!.Issues.Count == 0 &&
    !edit.TryBuild(out _, out var parseError) && parseError is FormatException,
    "Suspend checks while parsing fails");
edit.Revert();
Check(!edit.HasChanges && edit.Problems.Count == 0 && edit.Fields.Start.Value == 30 && edit.Fields.End.Value == 40,
    "Revert to the accepted snapshot");

var warning = schema.BeginEdit(original);
warning.Fields.End.Set(95);
Check(!await warning.CommitAsync(Save) && warning.Problems is [{ Warning: true }] &&
    await warning.CommitConfirmedAsync(Save) && saves == 2, "Warnings can be confirmed");

var disabled = schema.BeginEdit(original, validation: false);
disabled.Fields.Start.Set(30);
Check(disabled.Validation == null && !disabled.TryBuild(out _, out var rejected) && rejected is InvariantException &&
    !await disabled.CommitAsync(Save) && !await disabled.CommitConfirmedAsync(Save) && saves == 2,
    "Turning off the preview cannot bypass the factory");
disabled.ValidateWithAsync((_, _) => throw new Exception("Invalid model reached remote validation"));
await disabled.ValidateAsync();
Check(disabled.AsyncState == EditCheckState.Required, "No remote check for an invalid model");

var remote = schema.BeginEdit(original);
remote.Fields.Start.Set(15);
var reply = new TaskCompletionSource<IReadOnlyList<EditProblem>>();
remote.ValidateWithAsync((_, _) => reply.Task);
var pending = remote.ValidateAsync();
Check(remote.AsyncState == EditCheckState.Pending, "Awaiting remote check");
remote.Fields.Start.Set(30);
reply.SetResult([new("", "obsolete")]);
await pending;
Check(remote.AsyncState == EditCheckState.Required && remote.Problems.Count == 2 &&
    remote.Problems.All(p => p.Code == "InvalidRange") && !await remote.CommitConfirmedAsync(Save) && saves == 2,
    "Ignore stale results and retain current invariant targets");

// RV06. Conversion must precede the same invariant, including the warning confirmation path.
var converted = schema.BeginEdit(original);
var seconds = new EditConversions()
    .Add(converted.Fields.Start, "s", m => m * 60m, s => checked((int)(s / 60m)))
    .Add(converted.Fields.End, "s", m => m * 60m, s => checked((int)(s / 60m)));
var startSeconds = seconds.Bind(converted.Fields.Start, () => new(EditMode.Editable), en);
var endSeconds = seconds.Bind(converted.Fields.End, () => new(EditMode.Editable), en);
Check(!startSeconds.Input("1801") && converted.HasInvalidInput && converted.Problems.Count == 0 &&
    converted.Fields.Start.Value == 10 && !await converted.CommitConfirmedAsync(Save) && saves == 2,
    "Inexact seconds must not reach validation or storage");
Check(startSeconds.Input("1800") && converted.Fields.Start.Value == 30 &&
    converted.Problems.Count == 2 && converted.Problems.All(p => p.Code == "InvalidRange") &&
    !converted.HasInvalidInput, "Validate converted minutes and identify both fields");
DeliveryWindow.Calls = 0;
Check(!await converted.CommitConfirmedAsync(Save) && DeliveryWindow.Calls == 1 && saves == 2,
    "No factory call or save for a rejected converted candidate");
Check(endSeconds.Input("2400") && await converted.CommitAsync(Save) && saves == 3 &&
    converted.Original is { Start: 30, End: 40 }, "Save once after correction");

var label = Label.StructureSchema.BeginEdit(Label.Create("Box"));
label.Fields.Name.Set(null!);
Check(label.Validation?.Issues is [{ Code: "RequiredAttribute", Targets: ["$/Name"] }] &&
    !label.TryBuild(out _, out var missing) &&
    missing is InvariantException { Violations: [{ Code: "RequiredAttribute", Members: ["Name"] }] },
    "Skip dependent rules for missing non-null inputs");
label.Fields.Name.Set("");
Check(label.Validation?.Issues is [{ Code: "NotEmpty" }], "An empty string still runs the declared rule");

var parcel = ParcelLabel.StructureSchema.BeginEdit(ParcelLabel.Create("Box", "B"));
parcel.Fields.Name.Set(null!);
Check(parcel.Validation?.Issues is [{ Code: "RequiredAttribute" }, { Code: "MissingName", Warning: true }] &&
    !await parcel.CommitConfirmedAsync((_, _) => throw new Exception("Saved a missing required name")),
    "Only the warning accepting null can inspect the missing name");
parcel.Fields.Name.Set("Large box");
parcel.Fields.Alias.Set(null);
Check(parcel.Validation?.Issues is [{ Code: "MissingAlias" }, { Code: "LongName", Warning: true }] &&
    !ParcelLabel.TryCreate("Large box", null, out _, out var absent) && absent is [{ Code: "MissingAlias" }],
    "The nullable invariant still runs and the length warning resumes after correction");

var (booked, shipped) = await Consignment.CheckEdit();
foreach (bool generated in new[] { true, false })
{
    var shipping = generated ? Consignment.StructureSchema : StructureSchema.From<Consignment>("consignment");
    Check(shipping.Validate(booked, useGeneratedRules: generated).Issues is
        [{ Code: "DeclarePieces", Warning: true, Targets: ["$/DeliveryDay", "$/Pieces"] }] &&
        shipping.Validate(shipped, useGeneratedRules: generated).Issues.Count == 0,
        "The snapshot and draft must agree on omitted and corrected counts");
}

// Rules can observe representations that the default equality comparers ignore.
// 同じ瞬間でもオフセットを、同じ ticks でも Kind を規則から判別できる。
var stamp = booked.BookedAt;
var clocks = LocalStamp.StructureFields;
var timed = LocalStamp.StructureSchema
    .WithComparer(clocks.Instant, EqualityComparer<DateTimeOffset>.Create((a, b) => a.EqualsExact(b)), "offset")
    .WithComparer(clocks.Local, EqualityComparer<DateTime>.Create((a, b) => a == b && a.Kind == b.Kind), "kind")
    .BeginEdit(LocalStamp.Create(stamp, stamp.DateTime));
Check(timed.Validation!.IsValid, "Initial wall clock time");
timed.Fields.Instant.Set(stamp.ToUniversalTime());
Check(timed.Validation!.Issues is [{ Code: "Matches" }], "Recheck a changed offset at the same instant");
timed.Fields.Instant.Revert();
Check(timed.Validation!.IsValid, "Original offset restored");
timed.Fields.Local.Set(DateTime.SpecifyKind(stamp.DateTime, DateTimeKind.Utc));
Check(timed.Validation!.Issues is [{ Code: "Matches" }], "Recheck a changed kind at the same ticks");

Console.WriteLine("Invariants editing contracts passed (snapshots, drafts, translation, history, commits, asynchronous checks, consignments)");

[GenerateInvariantFactory, GenerateStructureSchema("local-stamp"), GenerateStructureEdits]
public sealed partial class LocalStamp
{
    public DateTimeOffset Instant { get; }
    public DateTime Local { get; }

    [Invariant(nameof(Instant), nameof(Local))]
    private static bool Matches(DateTimeOffset instant, DateTime local) =>
        local.Kind == DateTimeKind.Unspecified && local == instant.DateTime;
}

[GenerateInvariantFactory, GenerateStructureSchema("window"), GenerateStructureEdits]
[StructureDisplayResource(typeof(Text))]
public sealed partial class DeliveryWindow
{
    internal static int Calls;

    [Range(0, 100), StructureSchemaMemberId("startsAt")]
    public int Start { get; }
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "InvalidRange")]
    private static bool Ordered(int start, int end)
    {
        Calls++;
        return start < end;
    }

    [StructureRule(nameof(End), Warning = true)]
    private static bool Short(int end) => end < 90;
}

[GenerateInvariantFactory, GenerateStructureSchema("label"), GenerateStructureEdits]
public sealed partial class Label
{
    public string Name { get; }

    [Invariant(nameof(Name))]
    private static bool NotEmpty(string name) => name.Length > 0;
}

[GenerateInvariantFactory, GenerateStructureSchema("parcel-label"), GenerateStructureEdits]
public sealed partial class ParcelLabel
{
    public string Name { get; }
    public string? Alias { get; }

    // These valid rule names also occur as parameters of the generated validation methods.
    [Invariant(nameof(Alias), Code = "MissingAlias")]
    private static bool args(string? alias) => alias != null;

    [StructureRule(nameof(Name), Code = "LongName", Warning = true)]
    private static bool row(string name) => name.Length <= 8;

    [StructureRule(nameof(Name), Warning = true)]
    private static bool MissingName(string? name) => name != null;
}

namespace InvariantsEditingContracts
{
    internal sealed class Text;
}
