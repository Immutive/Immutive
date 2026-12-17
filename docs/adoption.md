# Is StructuralView a fit for my app?

[日本語](adoption.ja.md) · [All guides](README.md)

Start with one decision your team makes in more than one place. For example, when a line moves, do the screen, the report and the audit log still follow the same ID?

| What you need | What to try |
|---|---|
| Read a known field once | Direct C# access or a LINQ lookup is usually enough. |
| Keep matching rules consistent across views | [Move a line](https://immutive.github.io/StructuralView/playground/?case=48&value=50), then [reuse a comparison](concepts.md). |
| Hide a field on screen and keep it in a review | [Compare selection and display](display.md). Enforce access control before exposing data. |
| Let people reopen their own reports | [Save field selections](restart.md) and test upgrades with real saved settings. |
| Track edits to a live object | Capture immutable, acyclic snapshots first. StructuralView cannot reconstruct earlier values from a mutated instance. |

## Can I use my existing model?

The input and everything reachable from it must stay immutable. Unchanged branches can be shared. Choose stable keys and side-effect-free getters. [See an update that shares data](../tests/ChangeReuse/ImmutableInputs.cs)

For a model you can annotate, start with the generator. A [handwritten definition](views.md) works for third-party types. The [reflection examples](views.md) require runtime type metadata and dynamic code generation.

## How can we decide as a team?

1. **Try a copy.** Run the [first comparison](package-usage.md) separately. Choose the [released package](overview.md#install-the-published-version) or the development build explicitly. The Playground follows development.
2. **Check one report in parallel.** Keep the current output. Feed both implementations the same two snapshots. Check the IDs, changed values and omissions for a move, a deletion and a hidden charge.
3. **Measure the cost.** Compare elapsed time and allocations on representative data. Separate building the schema from reusing it. Check the [measurements](../benchmarks/README.md) and [comparison conditions](../benchmarks/Competitors/README.md) before extrapolating.
4. **Keep a way back.** Switch one report at a time. Preserve the old settings and reader until the new results are accepted. If they differ, keep serving the original report and retain the failing example as a test.

## What can we rely on?

The project uses the [MIT license](../LICENSE). During v0, check the [upgrade guide](compatibility.md) before changing versions. Pin the package and test your saved selections. Review the [verification scope and limits](assurance.md) and [open decisions](https://github.com/Immutive/StructuralView/issues/16) with the team.
