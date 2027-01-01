# Immutive

**Define meaning. Derive behavior.**

Immutive is a set of .NET libraries for building software that helps people complete tasks safely and efficiently. Define types and rules once in C#, then combine the comparison, validation and editing operations they provide.

[日本語](README.ja.md) · [Product guides](https://immutive.github.io/Immutive/)

[Try the Configuration Editor](examples/ConfigurationEditor/) to edit worker limits and queues together, review a change and restore a previous configuration.

[Try Orders & inventory](examples/BusinessDataManagement/) to search 100,000 products and reserve stock across orders with SQLite. Order 13 and 28 units of the same product on two lines when only 40 are available. Both quantity fields show the error. Change 28 to 27 and save the whole order.

[Try device control, data processing and reporting](examples/WorkflowLab/) to confirm a move after a lost reply without sending it again, correct an invalid batch and publish a report only when the counts determine the result.

[Try Invariants with Purity](products/Purity/Guide.md#check-an-invariants-rule) in a separate order example. It reports both errors at once for a quantity of 0 and a discount of 101%. Change `||` to `|` in the unit price rule and the example fails to build with `PURE002` because the rule could divide by zero.

| Product | What it does | Resources |
|---|---|---|
| StructuralView | See exactly what changed in a model. | [Guide](https://immutive.github.io/Immutive/StructuralView/) · [Source](products/StructuralView/) |
| Invariants | Create only valid models. | [Guide](https://immutive.github.io/Immutive/Invariants/) · [Source](products/StructuralView/src/Immutive.Invariants/) |
| ValueCollections | Compare immutable collections by content. | [Guide](https://immutive.github.io/Immutive/ValueCollections/) · [API](https://immutive.github.io/Immutive/ValueCollections/api/) · [Example](products/ValueCollections/examples/QuickStart/) |
| Immutability | Enforce immutability at build time. | [Guide](https://immutive.github.io/Immutive/Immutability/) · [Diagnostic rules](products/Immutability/README.md) · [Prototype comparison](docs/immutability-gap.md) |
| Purity | Find hidden inputs that change the result of a C# calculation. | [Get started](https://immutive.github.io/Immutive/Purity/) · [API](https://immutive.github.io/Immutive/Purity/api/) · [Development](https://immutive.github.io/Immutive/Purity/next/) · [First example](products/Purity/examples/FirstCheck/Program.cs) |
| Optimize (local beta) | Reuse integer totals after editing an immutable list. | [Guide](https://immutive.github.io/Immutive/Optimize/) · [Source](products/Optimize/) |
| SemanticCollections (source only) | Find a range in a sorted sequence, including all ties, even after a correction. | [Guide](https://immutive.github.io/Immutive/SemanticCollections/) · [Source](products/SemanticCollections/) |
| Interning (source only) | Share equal records and their children without losing differences such as decimal scale. | [Guide](https://immutive.github.io/Immutive/Interning/) · [Source](products/Interning/) |
| Memoization (source only) | Reuse a calculation for immutable inputs with explicit key matching and lifetime. | [Guide](https://immutive.github.io/Immutive/Memoization/) · [Source](products/Memoization/) |
| StateMachines ([1.0.0-rc.1](https://github.com/Immutive/Immutive/releases/tag/statemachines/v1.0.0-rc.1)) | Handle events, issue commands and check the same transition for counterexamples. | [Guide](https://immutive.github.io/Immutive/StateMachines/) · [Source](products/StateMachines/) · [Examples](https://immutive.github.io/Immutive/StateMachines/workflows/) |
| RollingStatistics (preview) | Track the mean, sample variance and extrema of the latest measurements. | [Guide](https://immutive.github.io/Immutive/RollingStatistics/) · [Source](products/RollingStatistics/) |

All libraries are developed here. [Open an issue](https://github.com/Immutive/Immutive/issues/new) or submit a pull request in this repository. Each product has its own checks and versions. See [GitHub Releases](https://github.com/Immutive/Immutive/releases) for published packages. Optimize, SemanticCollections, Interning and Memoization are currently built from source. StructuralView 0.4.0 and ValueCollections 1.0.1 and 1.0.2 are unlisted and deprecated on NuGet.org.

## Find the skill for a restored package

After restore, select the project and target framework in `obj/project.assets.json`. For each resolved package (including dependencies), find its `libraries` entry and open `<path>/skills/<name>/SKILL.md` under the matching `packageFolders` root. Use the README there if an older package has no skill. Repeat after updates or removal. A cached copy may belong to another project. Registration with an assistant is optional.

## Plans and migration

Follow each goal from the Immutive philosophy to the work in progress on the [development dashboard](https://immutive.github.io/Immutive/status/ja/#purposes) (Japanese).

[Design principles and evaluation criteria](docs/design-principles.md) · [Legacy issue mapping](docs/backlog.md) · [Pages](docs/pages-route.md) · [Release checks](docs/release-route.md) · [Archived repositories](docs/retirement.md) · [Migration record](https://github.com/Immutive/Immutive/issues/3)

## Development

- [Organization policy](policy/development.md) · [Contributor instructions](AGENTS.md) · [Product CI](docs/routing.md)
- [Check package quality](assurance/README.md) · [Preview the site](portal/README.md)
- [Repository history](docs/provenance.md) · [Migration and recovery](docs/transition.md)
- [Immutability development trial](https://github.com/Immutive/Immutive/blob/612edd990b9d15f75dee847af4022e571931e7780ff019f9e457b2b2e8f3187f/README.md) · [CI measurements](docs/measurements.md) · [Design example](docs/understanding.md)

Some internal project records are in Japanese. Each product directory contains the applicable license and notices.
