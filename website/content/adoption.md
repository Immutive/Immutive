# Is StructuralView a good fit?

Try it when several screens need to agree on **which object changed, which values changed and which changes are visible**. For a single lookup or a fixed pair of values, start with the simplest C# that answers your question.

## What would you write yourself? {#manual}

[Pilot the library on one screen and keep a way back](#measure)

Suppose you only need to count items whose `Position.X` changed between [the two lists in the guide](../concepts/#inputs). If both lists contain the same IDs, each exactly once, this loop is enough.

{{code:basicManual}}

Only `X` changes in these inputs. The [sample project]({{base}}sample.zip) checks that this loop and the [full comparison](../comparison/#compare) both count two changes. [Select A only](../?scope=a&file=compare#demo) and the comparison returns one change. The loop still counts both.

The loop ignores changes to `Y` and skips new IDs. If an ID disappears or matches twice, `Single` throws.

| Requirement | A starting point | What to check |
|---|---|---|
| Read a few known fields | C# properties, LINQ or a shared helper | Missing items and duplicate keys |
| Convert the model to a DTO | A constructor or a mapper such as Mapperly | Which code matches and compares two DTOs |
| List differences between objects | A comparison library such as CompareNETObjects | Configure keys and test additions, removals and reordering |
| Keep a tree, table and localized output consistent | A StructuralView schema and shared comparison | Account for changes excluded by selection and [changes hidden in the UI](../display/) |

These approaches can coexist. For example, use a mapper to capture immutable settings, then compare two revisions in a review screen. See [the service settings example](../examples/#service) and its [plain C# comparison](../playground/?file=manual).

## Budget for integration {#cost}

- **Build.** Verify the [framework, generator and package requirements](../guide/#packages) in the actual app. The project is [MIT licensed]({{github}}/LICENSE). Include the license notice with redistributed copies.
- **Data.** Model stable keys and capture immutable, acyclic snapshots. Rolling a mutable object back in place loses the previous state. For incompatible versions of your own model, map both to a common structure first.
- **Security.** Authorize access before sending anything to a client. A hidden field, a raw key or the underlying comparison can still contain sensitive data. The application owns persistence, concurrency, approvals, audit records and deployment.
- **Maintenance.** Version saved choices and business rules. Test a [migration](../migration/) against real selections and known inputs before updating the stored copy.

<!-- next -->
## What to check before adopting v1.0 {#candidates}

The [roadmap](https://github.com/Immutive/StructuralView/issues/16) targets six packages for v1.0. Core, Validation, Editing, Blazor, WinForms and WPF are all included in this development build. Check the combination you intend to ship.

- **Model**  Decide when to [edit by position](../editing/#values) and when to follow a row by both parent and child keys. See the [editing requirements](https://github.com/Immutive/StructuralView/issues/171) for supported shapes.
- **Deployment**  Keep references aligned on .NET 10 and 11. With trimming or Native AOT, exercise generated code, validation attributes and labels under your actual publish settings. Check what metadata reflection and custom rules require.
- **Interface**  Test the Blazor interactive mode or Windows desktop environment you use. Check the [device results](https://github.com/Immutive/StructuralView/issues/191) for Excel, screen readers, touch and moving windows between displays with different DPI settings.

The [Linux x64 Native AOT check]({{github}}/tests/StructuralView.AotSmoke/EditLimits.cs) uses generated editing, a range attribute and a two-field rule. It does not cover arbitrary reflection, standalone validation or Windows UI publishing. Test your own model in the published application.
<!-- /next -->

## Pilot one screen and keep a way back {#measure}

1. **Start with reads.** Keep the old screen. Pass the same inputs to your implementation and the [sample](../examples/). Match IDs, kinds and values after reordering, a missing key and a change outside the visible branch.
2. **Measure equivalent work.** Separate startup and schema construction from comparison and formatting. Compare [time, allocations and retained memory](../performance/#measure) on real inputs.
3. **Switch one screen** with an application setting once results and costs meet your requirements. Keep the existing save path. Consider editing support when you need drafts.
4. **Roll back.** [Save new selections separately](../migration/#rollback). If the results differ, switch back to the old screen and replay the inputs with the original settings. Switching screens cannot undo saved data.

[Benchmark methodology]({{github}}/benchmarks/Competitors/README.md) · [Coverage and limits]({{github}}/docs/assurance.md)
