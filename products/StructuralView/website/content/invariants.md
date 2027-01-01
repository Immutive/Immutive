# Invariants · Check values before creating a model

**Reject delivery windows that end before they start.** Use `Immutive.Invariants` to check both times when you create the model. Each must fall between 0 and 60 minutes after dispatch. The times can be equal.

The package works on .NET 10 without a StructuralView schema.

## Define the model and the rule {#model}

These excerpts come from [Program.cs]({{github}}/website/invariants/Program.cs). `DeliveryWindow` describes the time window and `Text` identifies the translation resources. The `InOrder` rule checks that `Start` is no later than `End`.

{{code:invariantModel}}

Declare a top-level, non-generic `sealed partial class` or a non-positional `sealed partial record` in one place. The generator adds a private constructor and two public factories.

The sample uses `Text` to [translate violations](#messages). If you only need codes and member names, omit the `Text` class and use `[GenerateInvariantFactory]`.

- Apply `partial` to the type only. Use public get-only auto-properties without initializers. [INV001](../api/generator/#INV001) rejects custom getters and partial properties because they could return a different value from the one the factory checked.
- Use `bool`, `char`, signed and unsigned 8-, 16-, 32- and 64-bit integers, `float`, `double`, `decimal`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, enums or their nullable forms. For text, choose `string` or `string?`. A [child model](#plan) must have its own generated factory in the same compilation. Custom structs, collections, direct self-references and child models from other assemblies are unsupported.
- For DataAnnotations, use inclusive `Range(int, int)` on an `int` or `int?` property. A null `int?` passes the range check. Use a static rule to require a value. [INV002](../api/generator/#INV002) rejects other validation attributes.

The static method receives values in the order specified by [`Invariant`](../api/invariants-invariantattribute/). Keep it free of side effects and safe to call even when an input falls outside its range. Both properties are reported together if the check fails.

With Invariants 1.2.0, add `GenerateRules = true` to the factory attribute. Select the entries of `DeliveryWindow.Rules` whose `Members` include `Start`. Pass `new DeliveryWindow.Input(30, 20)` to each `IsSatisfied`. The range passes and the ordering check fails. Call `Evaluate()` on that input to check the whole model before accepting it.

With Invariants 1.3.0, enable `GeneratePartial = true` to check `new DeliveryWindow.Partial { Start = 61 }.Evaluate()`. `Missing` contains End. The range violation has `DeclaredRange` from 0 through 60. Other rules can narrow the options. Supplying 0 or null counts as input. Accept only a non-null model after all inputs are supplied.

With Invariants 1.4.0, three separate rules requiring `Start >= 30`, `Start <= End` and `End <= 20` trigger [INV005](../api/generator/#INV005). If the deadline can move to 30, updating that bound permits a window from 30 to 30. An absent diagnostic does not prove feasibility.

With the [optional analysis tool]({{github}}/src/Immutive.Invariants/README.md#analyze-valid-inputs-and-changes) in Invariants 1.5.0, try `--analyze Factories.dll Factories.DeliveryWindow End=20 --change End=19` on a trusted build. Only start time 20 becomes invalid. The tool prints example inputs. Incomplete runs cover only the rows checked.

In 1.6.0, use [the same tool]({{github}}/src/Immutive.Invariants/README.md#find-a-witness-or-a-minimal-conflict) on a trusted Release build with `--solve Factories.dll Factories.DeliveryWindow Start=21 End=0..20 --minimum`. The rule `InOrder` alone rules out the entire interval. Set `Start=20` and the tool finds `End=20`. Unsupported instructions or a search limit reached before completion give exit code 2.

In 1.7.0, try [searching with Z3]({{github}}/src/Immutive.Invariants/README.md#check-shipments-from-two-warehouses-with-z3) on the same build when several rules constrain a total. Only `--solve` with `--z3` and the absolute path of a separately installed executable starts Z3.

In 1.8.0, [check prices and approvals on an order]({{github}}/src/Immutive.Invariants/README.md#check-prices-and-approvals-on-an-order). Add `--finite` to `--solve` and specify each input. The tool runs your existing C# rules, including rounding and branches by payment method.

## Choose a factory {#create}

In this excerpt from `Main`, keep the end at 20 minutes and change only the start from 10 to 30 minutes.

{{code:invariantCreate}}

```text
10–20
Order: Start, End
```

Use [`Create`](../api/generator/#Create) when a violation is exceptional. It throws [`InvariantException`](../api/invariants-invariantexception/) on failure. For user input, [`TryCreate`](../api/generator/#TryCreate) gives you the result and the [violations](../api/invariants-violation/) in one call.

- **10, 20** creates a window. **20, 20** also succeeds. On success `TryCreate` supplies a non-null model and an empty list.
- **30, 20** returns `false`. The model is `null`. The list contains one violation with code `Order` and members `Start` and `End`. Show that message next to both controls.

To change just the start time, pass the existing end time back to the factory with `DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors)`. If the new start is later than the end, `updated` is null and the original `window` stays unchanged.

A null value for a `string` produces a `RequiredAttribute` violation. Only the invariants that need that value are deferred. For `string?`, the rule receives null.

## Show one violation in two languages {#messages}

The factory checks the input once. Call [`GetMessage`](../api/invariants-violation/#member-getmessage) on the same violation when the user switches languages. If you used `Create`, read the violations from `InvariantException.Violations`.

{{code:invariantMessages}}

For **30, 20** the two lines read “End cannot be earlier than start.” and “終了時刻を開始時刻以降にしてください。” Both refer to `Order` on `Start` and `End`.

Put [Text.resx]({{github}}/website/invariants/Text.resx) and [Text.ja.resx]({{github}}/website/invariants/Text.ja.resx) at the project root. Here `Factories.Text` matches the project's root namespace and the resource name. The lookup for `ja-JP` finds the parent language `ja`. The lookup for `en-US` falls back to the default English file.

### Share a message and override it for one field {#shared}

Both languages use the field override for Start and the model override for End.

| Input | Key and English result | Japanese result |
|---|---|---|
| **-1, 20** | `DeliveryWindow_Start_Range` · Choose a start time between 0 and 60 minutes. | 開始時刻は0～60の範囲で指定してください。 |
| **10, 61** | `DeliveryWindow_Range` · End time must be between 0 and 60 minutes. | 終了時刻は0～60の範囲で指定してください。 |

Select the first nonblank entry in the neutral .resx in field, model, shared order. Translate that key in every language. ResourceManager searches parent cultures and the default resources for that key only.

| Rule | Priority in the neutral file | Message |
|---|---|---|
| Range | `Type_Member_Range` → `Type_Range` → `Range` | `{0}` is the field label, `{1}` the minimum and `{2}` the maximum. |
| Required reference | `Type_Member_Required` → `Type_Required` → `Required` | `{0}` is the field label. |
| Custom rule on one member | `Type_Member_Code` → `Type_Code` → `Code` | Literal text, including braces. |
| Custom rule on several members | `Type_Code` → `Code` | Literal text. The example uses `DeliveryWindow_Order`. |

Give labels and messages distinct keys. For example, `Limit_Range` can be both the label for `Limit.Range` and a model-wide range message. Supply a field message under `Limit_Range_Range`, or use `[Display]` to point the label to a different resource. Deploy translations before the first lookup.

Replace `Type` and `Member` with the model and property names. The default label key is `Type_Member`. For custom rules, `Code` defaults to the method name. If no message is found or the selected template is malformed, `GetMessage` returns the violation code, such as `RangeAttribute`. See the [standalone checks]({{github}}/tests/InvariantsContracts/Program.cs).

<!-- validation -->
For a model with a schema, you can omit `ResourceType` and use `[StructureDisplayResource(typeof(Text))]` on the model or assembly. Lookup checks the model, then the assembly, then the factory attribute. If the factory also names a resource, a different type triggers [INV002](../api/generator/#INV002). When generating a schema in another assembly, make the resource type accessible there too. [Validation](../validation/#messages) shares the message format. Use a [warning](../validation/#rules) there when the value is acceptable but deserves attention. A failed invariant always prevents construction.
<!-- /validation -->
<!-- editing -->

[Editing](../editing/#input) uses the same templates for typed draft values, so you can reuse the translations before saving.
<!-- /editing -->

## Require a shipping date only for express delivery {#dispatch}

Standard delivery lets you pick a date later. Use `DateOnly?` for both the property and the rule parameter so the rule receives null when the date is missing.

{{code:dispatchModel}}

{{code:dispatchCreate}}

The first two calls succeed. For express delivery without a date, `accepted` is false and the `CanShip` violation identifies both the method and the date. The factory stores dates and times as supplied, preserving `DateTime.Kind` and `DateTimeOffset.Offset`.

Rules receive unnamed enum values and flag combinations unchanged. This example rejects unknown services with `_ => false`.

### Keep an omitted field or clear it explicitly {#draft}

To switch an express shipment to standard delivery and clear its date, edit a draft in your application. The draft can hold incomplete input while the original `Dispatch` stays valid.

{{code:dispatchDraft}}

Start with the current values. Each time the user submits the form, pass the complete draft to `TryCreate` once.

{{code:dispatchUpdate}}

- `retained` sets `Method` to its default value, `Service.Standard`. Omitting `ShipDate` keeps February 29.
- `cleared` explicitly sets the date to `null`. Express delivery still needs a date, so `canClear` is false and `invalid` is null.
- Changing the method on that draft makes both edits valid together. Replace the original with `replacement` only when `changed` is true.

For a partial JSON request, check which fields were supplied before applying the edits. A nullable value alone cannot distinguish an absent field from an explicit `null`.

## Change a window and its deadline together {#plan}

A window can be valid on its own and still end after the promised deadline. Put that rule on the parent. Declare the following model alongside `DeliveryWindow` and `Dispatch`.

{{code:planModel}}

Start with the `standard` shipment and the 10–20 minute `window` above. Reuse the shipment when moving the window to 30–40 minutes.

{{code:planUpdate}}

With the original deadline of 20, `fits` is false, `rejected` is null and `conflicts` contains `WithinDeadline` for `Window` and `Deadline`. Passing the new deadline of 40 at the same time succeeds. The original plan stays unchanged.

The factory checks the parent rules against the supplied children. It reuses each child without rerunning the child’s rules. A missing required child produces `RequiredAttribute` and skips only dependent rules. For `DeliveryWindow?`, the rule must also take `DeliveryWindow?` and handle null. Use `[Immutable]` from Immutive.Immutability for an additional build check. That attribute alone cannot qualify a type as a child.

<!-- editing -->
In a generated editor, a rule that needs a child object runs when the parent is built. To show the reason for rejection, inspect the `InvariantException` returned by `TryBuild`. A clean draft alone does not establish that the parent can be built.
<!-- /editing -->

<!-- query -->
## Suggest the closest valid start time {#query}

The user asked for a start at minute 30. Keep the end at minute 20 and let the user choose whether to accept a change. In Invariants 1.1, pass the original factory to [`Scan`](../api/invariants-invariantquery/#member-scan) through a function that returns null on rejection.

{{code:invariantQuery}}

[`Integers`](../api/invariants-invariantquery/#member-integers) tries 30, 29, 31, 28, 32 and so on. Ties go to the smaller value. After 20 calls (`CheckedCount`), the first match pairs `Input` 20 with the checked 20–20 `Model`. The original window is still 10–20.

`maxMatches: 1` stops the search there. [`IsFeasible`](../api/invariants-invariantqueryresult-2/#member-isfeasible) is `true`, but `IsComplete` is `false`. A limit of 19 checks would leave the answer unknown (`null`). Testing every minute from 21 to 30 would give `false` for that range.

To populate a list of start times, check the entire range in ascending order. The same rules accept minutes 0 through 20.

{{code:invariantChoices}}

Use a sequence without side effects. To tell whether the scan is complete, `Scan` may advance the sequence once past a limit without calling the factory. Each check still calls `TryCreate`, so input capture, if enabled, can record attempted values.
<!-- /query -->

## Run the example {#run}

Unzip the [sample]({{base}}sample.zip) and run it from the extracted folder.

```sh
dotnet run --project website/invariants
```

<!-- next -->
This example uses the source at the displayed commit. See `website/invariants/Factories.csproj` for the library and analyzer references. These factories come from Invariants and its generator.
<!-- /next -->
<!-- stable -->
Add [`Immutive.Invariants`](../guide/#packages) to the project declaring the model. The package includes its generator and analyzer.
<!-- /stable -->

The [build diagnostics](../api/generator/#INV001) flag unsupported model shapes, invalid rules and direct calls to the private constructor from model code. Reflection, unsafe code and suppressed diagnostics are outside this safeguard.

<!-- validation -->
Use [Validation](../validation/) to locate issues in a model that already exists. Its `schema.Validate(model)` operates on the complete schema. The factory generator adds no public `Validate` method.
<!-- /validation -->

## Quality for this version {#quality}

[Measurements and reproduction steps]({{github}}/eng/quality/README.md) cover runtime lines and branches on .NET 10 and 11, generated bytes for 40 models, consumer DLL size (including IL), and build times relative to a handwritten control. The ratios apply to the measured environment.

<!-- next -->
These checks cover only the source at that commit.
<!-- /next -->
<!-- stable -->
[Find the exact package and evidence on GitHub Releases](https://github.com/Immutive/Immutive/releases/tag/invariants/v{{invariantsVersion}}). Measurements were taken before distribution. NuGet repository signing changes the file hash.
<!-- /stable -->
