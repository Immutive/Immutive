using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using InvariantsEditingContracts;

[assembly: StructureDisplayResource(typeof(Text), KeyPattern = "{Type}_{Id}")]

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
        [{ Code: "Short", Warning: true } shortWindow] &&
        shortWindow.GetMessage(ja) == "時間帯が長すぎます。" && shortWindow.GetMessage(en) == "Long interval.",
        "A single-member warning can use a member or type message without preventing construction");
    int beforeAudit = DeliveryWindow.Calls;
    var missingKeys = current.GetMissingTranslations(ja, includeValidation: true);
    Check(current.GetMissingTranslations(ja.Parent, includeValidation: true).Count == 0 &&
        missingKeys.Count == 5 &&
        missingKeys.Contains(new(typeof(Text), "DeliveryWindow_Short")) &&
        missingKeys.Contains(new(typeof(Text), "DeliveryWindow_InvalidRange")) &&
        missingKeys.Contains(new(typeof(Text), "DeliveryWindow_Start_Range")) && DeliveryWindow.Calls == beforeAudit,
        "Accept the bound keys in ja, but report the original keys in ja-JP without rerunning rules");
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
var draft = edit.Validation!.Issues;
DeliveryWindow.Calls = 0;
Check(!DeliveryWindow.TryCreate(-1, -2, out _, out var violations) && DeliveryWindow.Calls == 1,
    "Collect both failures in one factory check");
try
{
    DeliveryWindow.Create(-1, -2);
    throw new Exception("The invalid window must fail construction");
}
catch (InvariantException ex)
{
    foreach (var language in new[] { ja, en, ja })
    {
        string[] expected = language == ja
            ? ["開始は0～100です。", "終了は開始より後に指定してください。"]
            : ["Start must be between 0 and 100.", "End must follow start."];
        Check(violations.Select(v => v.GetMessage(language)).SequenceEqual(expected) &&
            ex.Violations.Select(v => v.GetMessage(language)).SequenceEqual(expected) &&
            draft.Select(v => v.GetMessage(language)).SequenceEqual(expected) && DeliveryWindow.Calls == 2,
            "Switch languages on factory, exception and draft diagnostics without repeating checks");
    }
}
Check(draft is [{ Code: "RangeAttribute", Targets: ["$/startsAt"] }, { Code: "InvalidRange" }] &&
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

// Only the explicit edit factory advances the revision. It delegates construction to Create.
// 版番号を進めるのは編集用ファクトリだけで、構築は生成された Create に委ねる。
var order = OrderRevision.Create(7, 1);
var revision = OrderRevision.StructureSchema.BeginEdit(order, validation: false);
revision.Fields.Quantity.Set(0);
Check(!revision.TryBuild(out var invalidOrder, out var orderError) && invalidOrder == null &&
    orderError is InvariantException { Violations: [{ Code: "RangeAttribute", Members: ["Quantity"] }] } &&
    !await revision.CommitConfirmedAsync((_, _) => throw new Exception("Saved an invalid quantity")) &&
    ReferenceEquals(revision.Original, order) && revision.Fields.Quantity.Value == 0,
    "Reject the invalid revision without saving or losing the draft");
revision.Fields.Quantity.Set(2);
Check(await revision.CommitAsync((value, _) => Task.FromResult<OrderRevision?>(value)) &&
    revision.Original is { Revision: 8, Quantity: 2 } && order is { Revision: 7, Quantity: 1 },
    "Use the explicit edit factory with the original order and the corrected quantity");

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
var missingLabelKeys = Label.StructureSchema.GetMissingTranslations(ja, includeValidation: true);
Check(Label.StructureSchema.GetMissingTranslations(ja.Parent, includeValidation: true).Count == 0 &&
    missingLabelKeys.Count == 3 &&
    missingLabelKeys.Contains(new(typeof(Text), "Label_Name")) &&
    missingLabelKeys.Contains(new(typeof(Text), "Label_Name_Required")) &&
    missingLabelKeys.Contains(new(typeof(Text), "Label_NotEmpty")),
    "Include the factory's label, implicit requirement and rule in the translation audit");
label.Fields.Name.Set(null!);
Check(label.Validation?.Issues is [{ Code: "RequiredAttribute", Targets: ["$/Name"] }] &&
    !label.TryBuild(out _, out var missing) &&
    missing is InvariantException { Violations: [{ Code: "RequiredAttribute", Members: ["Name"] } required] } &&
    required.GetMessage(ja) == "荷札名は必須です。" && label.Problems.Single().GetMessage(ja) == required.GetMessage(ja) &&
    required.GetMessage(en) == "Parcel name is required." && label.Problems.Single().GetMessage(en) == required.GetMessage(en),
    "Use the factory's localized member name and skip dependent rules for a missing input");
label.Fields.Name.Set("");
Check(label.Validation?.Issues is [{ Code: "NotEmpty" } issue] && !Label.TryCreate("", out _, out var empty) &&
    issue.GetMessage(ja) == "荷札名を入力してください。" && empty.Single().GetMessage(ja) == issue.GetMessage(ja) &&
    issue.GetMessage(en) == "Enter a parcel name." && empty.Single().GetMessage(en) == issue.GetMessage(en),
    "An empty string still runs the rule and uses the factory's rule template");

Check(!ParcelSize.TryCreate(0, 0, out _, out var sizeErrors), "Both dimensions are out of range");
var size = ParcelSize.StructureSchema.BeginEdit(ParcelSize.Create(1, 1));
size.Fields.Width.Set(0);
size.Fields.Height.Set(0);
foreach (var language in new[] { ja, en })
{
    string[] expected = language == ja ? ["幅は1以上", "高さは10以下、1以上"] : ["Width ≥ 1", "Height ≥ 1"];
    Check(sizeErrors.Select(v => v.GetMessage(language)).SequenceEqual(expected) &&
        size.Validation!.Issues.Count == 2 &&
        size.Validation.Issues.Single(v => v.Targets.Single() == "$/w").GetMessage(language) == expected[0] &&
        size.Validation.Issues.Single(v => v.Targets.Single() == "$/Height").GetMessage(language) == expected[1],
        "Choose member then type then shared range templates independently of the custom label keys");
}
foreach (var sizeSchema in new[] { ParcelSize.StructureSchema, StructureSchema.From<ParcelSize>("parcel-size") })
    Check(sizeSchema.GetMissingTranslations(ja.Parent, true).Count == 0 &&
        sizeSchema.GetMissingTranslations(ja, true).Contains(new(typeof(Text), "ParcelSize_w")),
        "Keep the assembly label pattern when the factory names the same resource");

var parcel = ParcelLabel.StructureSchema.BeginEdit(ParcelLabel.Create("Box", "B"));
parcel.Fields.Name.Set(null!);
Check(parcel.Validation?.Issues is [{ Code: "RequiredAttribute" } nameMissing, { Code: "MissingName", Warning: true }] &&
    !ParcelLabel.TryCreate(null!, "B", out _, out var requiredName) &&
    requiredName.Single().GetMessage(ja) == "宛名を入力してください。" &&
    nameMissing.GetMessage(ja) == requiredName[0].GetMessage(ja) &&
    requiredName[0].GetMessage(en) == "Enter Addressee." && nameMissing.GetMessage(en) == requiredName[0].GetMessage(en) &&
    !await parcel.CommitConfirmedAsync((_, _) => throw new Exception("Saved a missing required name")),
    "Use a type-specific or shared required template. Only the warning accepting null inspects the missing name.");
parcel.Fields.Name.Set("Large box");
parcel.Fields.Alias.Set(null);
Check(parcel.Validation?.Issues is [{ Code: "MissingAlias" } aliasMissing, { Code: "LongName", Warning: true }] &&
    !ParcelLabel.TryCreate("Large box", null, out _, out var absent) && absent is [{ Code: "MissingAlias" }] &&
    !parcel.TryBuild(out _, out var failure) && failure is InvariantException { Violations: [var alias] } &&
    alias.GetMessage(ja) == "別名 {alias} が必要です。" && alias.GetMessage(en) == "Enter {alias}." &&
    new[] { ja, en }.All(language => aliasMissing.GetMessage(language) == alias.GetMessage(language) &&
        absent[0].GetMessage(language) == alias.GetMessage(language)),
    "Use the same member key for both languages. Keep braces literal and resume the length warning.");

// A valid change to a child can still exceed its parent's deadline.
var plan = DeliveryPlan.Create(original, 20);
var schedule = DeliveryPlan.StructureSchema.BeginEdit(plan);
schedule.Fields.Window.End.Set(40);
Check(!schedule.TryBuild(out var invalidPlan, out var parentFailure) && invalidPlan is null &&
    parentFailure is InvariantException { Violations: [{ Code: "WithinDeadline", Members: ["Window", "Deadline"] }] } &&
    !await schedule.CommitConfirmedAsync((_, _) => throw new Exception("Saved past the deadline")) &&
    ReferenceEquals(schedule.Original, plan), "Check the new child against the parent before saving");
Check(!DeliveryPlan.TryCreate(DeliveryWindow.Create(10, 40), 20, out _, out var deadlineErrors) &&
    schedule.Validation is { IsValid: false, Issues: [{ Code: "WithinDeadline", Warning: false, Targets: ["$"] }] } &&
    schedule.Problems is [{ Code: "WithinDeadline", Target: "" } rejectedPlan] &&
    new[] { ja, en }.All(language => rejectedPlan.GetMessage(language) == deadlineErrors.Single().GetMessage(language) &&
        schedule.Validation.Issues.Single().GetMessage(language) == rejectedPlan.GetMessage(language)),
    "An invariant rejected during construction must remain visible after the failed commit");
schedule.Fields.Deadline.Set(40);
Check(schedule.Problems.Count == 0, "Invalidate construction errors when the draft changes");
Check(await schedule.CommitAsync((value, _) => Task.FromResult<DeliveryPlan?>(value)) &&
    schedule.Original is { Window.End: 40, Deadline: 40 } && plan is { Window.End: 20, Deadline: 20 },
    "Commit both levels together, preserving the old snapshot");

var queued = DeliveryPlan.StructureSchema.BeginEdit(plan);
int remoteCalls = 0;
queued.ValidateWithAsync((_, _) =>
{
    remoteCalls++;
    return Task.FromResult<IReadOnlyList<EditProblem>>([]);
});
queued.Fields.Window.End.Set(40);
await queued.ValidateAsync();
Check(queued.AsyncState == EditCheckState.Required && remoteCalls == 0 &&
    queued.Problems is [{ Code: "WithinDeadline", Target: "" }] && queued.Validation?.IsValid == false,
    "Report construction failures before requesting remote validation");
queued.Fields.Window.End.Revert();
Check(queued.Problems.Count == 0, "Reverting must discard the rejected build");
queued.Fields.Window.End.Set(19);
await queued.ValidateAsync();
Check(queued.AsyncState == EditCheckState.Completed && remoteCalls == 1 && queued.Validation!.IsValid,
    "Only a repaired draft reaches the remote validator");

var warned = DeliveryPlan.StructureSchema.BeginEdit(plan);
warned.Fields.Window.End.Set(95);
Check(!await warned.CommitAsync((_, _) => throw new Exception("Saved before confirmation")),
    "Pause for warning confirmation");
var beforeBuild = warned.Validation!;
warned.ValidateWithAsync((_, _) => throw new Exception("Sent rejected plan"));
await warned.ValidateAsync();
Check(beforeBuild.Issues is [{ Code: "Short", Warning: true }] &&
    warned.Validation?.Issues is [{ Code: "Short" }, { Code: "WithinDeadline" }],
    "A failed build must not change an earlier validation result");

await Capacity.Check();
Check(StructureSchema.From<OrdinaryLimit>("ordinary").Validate(new OrdinaryLimit(0)).Issues.Single().GetMessage(ja) ==
    "Choose between 1 and 64.", "Keep the supplied fallback for ordinary DataAnnotations");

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

[GenerateInvariantFactory, GenerateStructureSchema("delivery-plan"), GenerateStructureEdits]
public sealed partial class DeliveryPlan
{
    public DeliveryWindow Window { get; }
    public int Deadline { get; }

    [Invariant(nameof(Window), nameof(Deadline))]
    private static bool WithinDeadline(DeliveryWindow window, int deadline) => window.End <= deadline;
}

[GenerateInvariantFactory, GenerateStructureSchema("order-revision"), GenerateStructureEdits]
public sealed partial class OrderRevision
{
    public int Revision { get; }
    [Range(1, 100)] public int Quantity { get; }

    [StructureFactory]
    public static OrderRevision Revise(OrderRevision original, int quantity) =>
        Create(checked(original.Revision + 1), quantity);
}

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

[GenerateInvariantFactory(ResourceType = typeof(Text)), GenerateStructureSchema("label"), GenerateStructureEdits]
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

[GenerateInvariantFactory(ResourceType = typeof(Text)), GenerateStructureSchema("parcel-size"), GenerateStructureEdits]
public sealed partial class ParcelSize
{
    [StructureSchemaMemberId("w"), Range(1, 10)]
    public int Width { get; }
    [StructureDisplayResourceKey("SharedHeight"), Range(1, 10)]
    public int Height { get; }
}

namespace InvariantsEditingContracts
{
    internal sealed class Text;
}
