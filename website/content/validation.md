# Validation without Editing

Validate an import, a request or a snapshot read from storage. One call checks fields and related values throughout the schema and returns errors and warnings with their locations. **No editing session or UI is required.**

## Reject a score of 101 {#standalone}

Reference [`Immutive.StructuralView.Validation`](../guide/#packages) in the model project. Its NuGet dependency on [Core](../core/) supplies the schema and source generator. Import `Immutive.StructuralView` and `System.ComponentModel.DataAnnotations`. The examples also use LINQ and `System.Globalization`.

<!-- next -->
For this development version, use the [source projects](../guide/#packages) from the same revision. The released Core package on its own cannot run this example.
<!-- /next -->

Put `Range` on the generated **property** of a positional record.

{{code:validationModel}}

In the calling method, pass a constructed value to [`Validate`](../api/structurevalidation/#member-validate).

{{code:validationCheck}}

**`valid` is false.** The single error has code `RangeAttribute` and target `$/Points`. With `new Score(100)`, the result is valid and the issue list is empty. The record stays unchanged.

Download the [sample project]({{base}}sample.zip) and run from the extracted folder. This project references only Core and Validation. [ValidationTour.cs]({{github}}/website/sample/ValidationTour.cs) contains all the checks on this page.

```sh
dotnet run --project website/validation
```

A direct range check is enough for a lone number. Use Validation when a nested value can appear in several rows or one rule can affect more than one field. The schema supplies the traversal, identity of each row and paths back to the values. The same declarations can check both imported and edited values.

## Choose a rule {#rules}

For an appointment, `18` and `9` are both valid hours. Their order still matters. An end time of `21` is allowed with a warning.

{{code:validationWindow}}

| Need | Write | What a failure produces |
|---|---|---|
| Presence, bounds, length or a pattern | DataAnnotations such as `Required`, `Range`, `StringLength` or `RegularExpression` | An error on the member. Add `Required` separately if null is forbidden. |
| A custom condition on one or more members | [`StructureRule`](../api/structureruleattribute/) on a static `bool` method | Returning false creates one issue for all named members. `Code` defaults to the method name, `ErrorMessage` to the code. |
| Advice that allows the value | `Warning = true` on a rule | The issue stays in the result. Warnings alone leave `IsValid` true. |
| The whole constructed object or a validation context | A custom `ValidationAttribute` or [`IValidatableObject`](#integrate) | An error on the returned members or, when none are supplied, the attribute target or object. |

Use `nameof` with **CLR member names**, in parameter order. Match the declared types exactly. Give each rule a unique method name and at least one value parameter. Keep rules deterministic and free of side effects. Throwing an exception interrupts validation. Return false for an ordinary violation.

## Find every affected value {#issues}

{{code:validationPaths}}

| Input | [`IsValid`](../api/structurevalidationresult/#member-isvalid) | [`Issues`](../api/structurevalidationresult/#member-issues) |
|---|---|---|
| `(9, 17)` | true | None |
| `(18, 9)` | false | One `Order` error on `$/Start` and `$/End` |
| `(9, 21)` | true | One `RegularHours` warning on `$/End` |

`Single()` is specific to these known inputs. Iterate over `Issues` in an application. Use `Code` for routing, `Warning` for severity and `Paths` to match the locations returned by [`Read`](../selection/). The example finds `Start = 18` and `End = 9` regardless of read order. For repeated rows keep the **whole path** as the key. For example, the [order and row checks]({{github}}/tests/ValidationContracts/Program.cs) use the same time window twice. The paths `$/Period/Start` and `$/Rows/7/Period/Start` distinguish the order itself from row 7.

`Targets` contains readable diagnostic strings. Two typed keys can produce the same text. A [manually constructed violation](../api/structureviolation/) accepts only text targets and has empty `Paths`. Preserve the original validation result for field navigation.

## Translate without running the rules again {#messages}

{{code:validationMessages}}

The same [violation](../api/structureviolation/) yields “Start must precede end.” and “開始時刻は終了時刻より前にしてください。” The sample declares `[assembly: StructureDisplayResource(typeof(Labels))]` in [Model.cs]({{github}}/website/sample/Model.cs). The [default]({{github}}/website/sample/Labels.resx) and [Japanese]({{github}}/website/sample/Labels.ja.resx) files contain these keys.

| Resource key | Purpose |
|---|---|
| `HourRange_Start` | Field label. [Display](../display/) and Validation can share it. |
| `HourRange_Start_Range` | Attribute template. `{0}` is the label, `{1}` and `{2}` are the lower and upper limits. Omit the `Attribute` suffix. |
| `HourRange_Order`, `HourRange_RegularHours` | Type name plus rule code. Supply the complete message. |

[`GetMessage`](../api/structureviolation/#member-getmessage) uses the requested culture and falls back to `Message` when no translation resolves. [`GetMissingTranslations`](../api/structurevalidation/#member-getmissingtranslations) checks the exact resource file without relying on a parent language. Pass `includeValidation: true` to include declared messages. The example checks `ja` and finds no missing keys. Supply extra `StructureResourceKey` values for dynamic messages. The audit reads declarations without building a model or running rules.

## Integrate existing checks {#integrate}

An existing .NET validator can return `ValidationResult` values with member names from `IValidatableObject.Validate`. This example flags a reserved name.

{{code:validationExternal}}

{{code:validationReflection}}

`reserved` contains an `IValidatableObject` error on `$/Name`. The application supplies translations for arbitrary text from external validators. `reflected` runs the earlier hour rule by reflection, with the same two paths as the generated call.

You can present an external diagnostic alongside these results. Even though its target text is also `$/Name`, this constructor has no typed path to attach. `hasLocation` is false.

{{code:validationManual}}

## Check schema and deployment constraints {#constraints}

- **Schema scope.** Validate an immutable, acyclic snapshot with the complete schema. Passing a [selection](../selection/) throws `ArgumentException`. Include the readable public members the rules depend on. A computed CLR property can have attributes. A display-only virtual scalar with no matching CLR member supplies no validation metadata.
- **Generation.** For a top-level, non-generic `partial class` or `partial record` reached from a generated schema in the same project, the generator detects `StructureRule`, checks the signature and emits a call. Use [`GenerateStructureValidation`](../api/generatestructurevalidationattribute/) explicitly on a rule type in a separate model project. A malformed generated rule reports `SVGEN005`. An invalid signature encountered at runtime can throw `InvalidOperationException`.
- **Deployment.** The default uses generated calls when available and otherwise invokes rules by reflection. Metadata lookup still uses reflection. Preserve members, attributes and rule methods when trimming. Check the [published build](../adoption/) with representative models.
- **Application policy.** `Validate` is synchronous and accepts a constructed snapshot. The caller handles parsing, remote checks, warning policy and persistence. It cannot validate a value the constructor already rejected.

<!-- editing -->
[Editing](../editing/#input) can check typed draft values before construction. Rules that require an instance run on the rebuilt candidate before saving. A warning requires explicit [confirmation](../editing/#commit) in a session. Use [`ValidateWithAsync`](../editing/#external) there for an application-supplied remote check.
<!-- /editing -->

[Validation API](../api/structurevalidation/) · [Checks for keys, maps and computed values]({{github}}/tests/ValidationContracts/SchemaIdentity.cs) · [Translation tests]({{github}}/tests/ValidationContracts/TranslationAudit.cs)
