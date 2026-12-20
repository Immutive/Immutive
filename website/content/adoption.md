# Is StructuralView a good fit?

Try it when several screens need to agree on **which object changed, which values changed and which changes are visible**. For a single lookup or a fixed pair of values, start with the simplest C# that answers your question.

## What would you write yourself? {#manual}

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

## Measure equivalent work {#measure}

In a [recorded benchmark]({{github}}/benchmarks/Competitors/results/2026-12-17T233433Z-52884938f6e1/README.md) at commit `52884938f6e1`, materializing 103 changes among 1,024 keyed entries took a median **189.12 μs** and allocated **108,456 bytes** with the generated schema on Linux x64, .NET 10.0.16. This historical measurement used distinct inputs in the same order and excluded startup. It cannot predict a browser session, memory retained by your UI or the performance of the version you are reading.

1. Replay the same inputs in your implementation and the [sample](../examples/). Verify IDs, kinds and values first. Include a reorder, a missing key and a change outside the visible branch.
2. Separate cold startup and schema construction from repeated comparisons. Time `HasChanges` for a yes/no decision, materialize `Changes` for a list and time formatting separately. For one-pass aggregation consider `VisitChanges`. Early termination can still require reading the keys.
3. Compare elapsed time, allocations and retained memory with your own data sizes. Keep the previous implementation available until one screen agrees on meaning and meets your budget.

[Benchmark methodology]({{github}}/benchmarks/Competitors/README.md) · [Coverage and limits]({{github}}/docs/assurance.md)
