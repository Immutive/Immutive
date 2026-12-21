# Validation without Editing

Check an import or a saved snapshot in one call. **Validation** finds errors and warnings and identifies the affected fields, even in nested rows. No editing session is required.

## Check a score before importing it {#standalone}

Reference [`Immutive.StructuralView.Validation`](../guide/#packages) in the model project. NuGet brings in [Core](../core/) for the schema and generator, and [Invariants](../invariants/) for checked construction.

<!-- next -->
For this development build use the [matching source projects](../guide/#packages). Released Core alone cannot run this example.
<!-- /next -->

Put `Range` on the record **property**. Pass the constructed model to [`Validate`](../api/structurevalidation/#member-validate) on the full generated schema.

{{code:validationModel}}

{{code:validationCheck}}

**101 fails** with one error, `RangeAttribute` on `$/Points`. Change 101 to **100** and `valid` becomes true with no issues. The record stays unchanged.

Unzip the [sample]({{base}}sample.zip) and run the standalone validation project without Editing.

```sh
dotnet run --project website/validation
```

[ValidationTour.cs]({{github}}/website/sample/ValidationTour.cs) uses `Immutive.StructuralView`, `System.ComponentModel.DataAnnotations`, LINQ and, for translation, `System.Globalization`.

| What do you need to check? | Start with |
|---|---|
| One number in one place | A direct C# range check may suffice. |
| A constructed model, including repeated rows | `Validate` runs synchronously. The app handles parsing, remote checks, warning policy and storage. |
<!-- editing -->
| Unfinished input before construction | [Editing](../editing/#input) reuses the rules on typed draft values. It can require a [remote check](../editing/#external) and requires [confirmation](../editing/#commit) for warnings. |
<!-- /editing -->

## Choose a rule {#rules}

An appointment from 18 to 9 passes both hour limits but fails the order check. An end time of 21 merits a warning.

| Check | Declaration | Result on failure |
|---|---|---|
| One field | DataAnnotations such as `Range`, `StringLength` or `RegularExpression` | One field error. Add `Required` to reject null. |
| A custom condition on one or more fields | [`StructureRule`](../api/structureruleattribute/) on a static `bool` method | Returning false produces one issue for all named fields. |
| An acceptable exception | `Warning = true` on a rule | A warning remains in `Issues`. Warnings alone leave `IsValid` true. |
| An instance or validation context | A custom `ValidationAttribute` or [`IValidatableObject`](#integrate) | An error on the returned members, or the attribute target or object if none are named. |

<!-- editing -->
[Models with a checked factory](../invariants/#dispatch) support only `Range(int, int)` on `int` and `int?` as validation attributes. To require a date only for express delivery, check the nullable `DateOnly?` input in an `Invariant` rule.

For a model using [Invariants](../invariants/), a missing required `string` in a draft produces a `RequiredAttribute` error on that field. A `StructureRule` taking `string?` can inspect null. A rule taking `string` waits for a value. Both receive an empty string.
<!-- /editing -->

{{code:validationWindow}}

Use `nameof` with CLR member names in parameter order. Match types exactly and give each rule a unique method name and at least one value parameter. The default `Code` is the method name, and `ErrorMessage` defaults to the code. Keep rules deterministic and free of side effects. Return false for violations. Exceptions interrupt validation.

## Distinguish errors, warnings and affected fields {#issues}

| Hours | [`IsValid`](../api/structurevalidationresult/#member-isvalid) | [`Issues`](../api/structurevalidationresult/#member-issues) |
|---|---|---|
| `(9, 17)` | true | None |
| `(18, 9)` | false | **One** `Order` error on **both** `$/Start` and `$/End` |
| `(9, 21)` | true | One `RegularHours` warning on `$/End` |

{{code:validationPaths}}

`affected` contains **Start = 18** and **End = 9** in any read order. This input has one issue, so the sample uses `Single()`. In an app, iterate over `Issues`.

| Task | Use |
|---|---|
| Identify the rule and severity | `Code` and `Warning` |
| Match a field in [`Read`](../selection/) | Typed `Paths`. Keep the whole path for rows. [These checks]({{github}}/tests/ValidationContracts/Program.cs) distinguish `$/Period/Start` from row 7’s `$/Rows/7/Period/Start`. |
| Show a location or [translate a message](#messages) | `Targets` for readable locations and `GetMessage` for text. Distinct keys can produce identical strings. |

## Translate without rerunning validation {#messages}

{{code:validationMessages}}

The same [violation](../api/structureviolation/) yields “Start must precede end.” and “開始時刻は終了時刻より前にしてください。” [`GetMessage`](../api/structureviolation/#member-getmessage) falls back to `Message` if no translation resolves.

[Model.cs]({{github}}/website/sample/Model.cs) declares `[assembly: StructureDisplayResource(typeof(Labels))]`. The [default]({{github}}/website/sample/Labels.resx) and [Japanese]({{github}}/website/sample/Labels.ja.resx) resources use these keys.

| Resource key | Content |
|---|---|
| `HourRange_Start` | Field label shared with [Display](../display/) |
| `Range` | Shared by all models. Drop the `Attribute` suffix. `{0}` is the label, `{1}` and `{2}` the bounds. |
| `HourRange_Range` | English template for both hours in this model. |
| `Policy_TimeoutMs_Range` | Include ms for this field alone. |
| `HourRange_Order`, `HourRange_RegularHours` | Type name plus rule code. Supply the complete message. |

**Define a translation once, then override it where needed.** For the end time, lookup tries `HourRange_End_Range` → `HourRange_Range` → `Range`. An end time of 25 uses the model template in English. In Japanese the shared `Range` wins over the English override. Blank values are skipped. If all keys are missing, lookup continues through parent cultures to the default language.

Reuse [the same templates as Invariants](../invariants/#shared). Use `Required` for required fields and `StringLength` for length limits. Field keys use CLR names. `StructureRule` uses its code, with only model and shared keys for multi-field rules. Rule text is literal, including braces, so keep rule codes distinct from attribute template keys.

[`GetMissingTranslations`](../api/structurevalidation/#member-getmissingtranslations) checks the exact language file without parent fallback, model construction or rule execution. Include declared messages with `includeValidation: true` and supply extra `StructureResourceKey` values for dynamic text. One matching key per rule is enough. An explicit `ErrorMessageResourceName` and any additional keys must each be present. The sample finds no missing keys for `ja`.

## Integrate existing checks {#integrate}

`IValidatableObject.Validate` can return a `ValidationResult` naming the fields. Here the reserved name “system” produces one `IValidatableObject` error on `$/Name`. The app translates external text.

<details><summary>Reserved name and the same hour rule called by reflection</summary>
{{code:validationExternal}}
{{code:validationReflection}}
</details>

`reflected` has the same two paths as the generated hour check. A [manually constructed violation](../api/structureviolation/) with the same target text as `reserved` has **empty Paths**. Keep the original result for field navigation.

<details><summary>External diagnostic with hasLocation = false</summary>
{{code:validationManual}}
</details>

## Check schema and deployment constraints {#constraints}

- **Input.** Use an immutable, acyclic model and a complete schema. A [selection](../selection/) throws `ArgumentException`. Include every readable public member used by the rules. Computed CLR properties support attributes. Display-only virtual scalars without matching members have no validation metadata. A value rejected by the constructor cannot reach `Validate`.
- **Generation.** For a top-level, non-generic `partial class` or `partial record` reached from a generated schema in the same project, the generator checks `StructureRule` signatures and emits calls. On a rule type in a separate project, specify [`GenerateStructureValidation`](../api/generatestructurevalidationattribute/). Invalid signatures can cause `SVGEN005` during generation or `InvalidOperationException` at runtime.
- **Deployment.** Validation uses generated calls when available and reflection otherwise. Metadata lookup always uses reflection. Preserve members, attributes and rule methods when trimming. Test representative models in the [published build](../adoption/).

[Validation API](../api/structurevalidation/) · [Keys, maps and computed values]({{github}}/tests/ValidationContracts/SchemaIdentity.cs) · [Translation tests]({{github}}/tests/ValidationContracts/TranslationAudit.cs)
