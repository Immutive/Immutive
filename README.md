# Immutive

.NET libraries for creating, comparing and editing immutable data.

[日本語](README.ja.md) · [Product guides](https://immutive.github.io/Immutive/)

All four libraries are developed here. [Open an issue](https://github.com/Immutive/Immutive/issues/new) or submit a pull request in this repository. Each product has its own checks, versions and [GitHub Releases](https://github.com/Immutive/Immutive/releases). StructuralView 0.4.0 and ValueCollections 1.0.1 and 1.0.2 are unlisted and deprecated on NuGet.org.

| Product | What it does | Resources |
|---|---|---|
| StructuralView | Use one schema to display, compare and edit models across six packages. | [Guide](https://immutive.github.io/Immutive/StructuralView/) · [Source](products/StructuralView/) |
| Invariants | Construct a model only when its values satisfy the rules you define. | [Guide](https://immutive.github.io/Immutive/Invariants/) · [Source](products/StructuralView/src/Immutive.Invariants/) |
| ValueCollections | Compare immutable collections by value. | [Guide](https://immutive.github.io/Immutive/ValueCollections/) · [API](https://immutive.github.io/Immutive/ValueCollections/api/) · [Example](products/ValueCollections/examples/QuickStart/) |
| Immutability | Check for mutable state and identify external types the analyzer cannot verify. | [Guide](https://immutive.github.io/Immutive/Immutability/) · [Diagnostic rules](products/Immutability/README.md) · [Prototype comparison](docs/immutability-gap.md) |

## Roadmap and migration

[Product plans](docs/roadmap.md) · [Issue mapping](docs/backlog.md) · [Pages](docs/pages-route.md) · [Release checks](docs/release-route.md) · [Archived repositories](docs/retirement.md) · [Migration record](https://github.com/Immutive/Immutive/issues/3)

## Development

- [Organization policy](https://github.com/Immutive/.github/blob/main/policy/development.md) · [Contributor instructions](AGENTS.md) · [Product CI](docs/routing.md)
- [Check package quality](assurance/README.md) · [Preview the site](portal/README.md)
- [Repository history](docs/provenance.md) · [Migration and recovery](docs/transition.md)
- [Immutability development trial](https://github.com/Immutive/Immutive/blob/612edd990b9d15f75dee847af4022e571931e7780ff019f9e457b2b2e8f3187f/README.md) · [CI measurements](docs/measurements.md) · [Design example](docs/understanding.md)

Some internal project records are in Japanese. Each product directory contains the applicable license and notices.
