# StructuralView

**Define once. View anywhere.**

[日本語](README.ja.md) · [Tutorial](https://immutive.github.io/Immutive/StructuralView/) · [Guides](https://immutive.github.io/Immutive/StructuralView/concepts/) · [API](https://immutive.github.io/Immutive/StructuralView/api/)

See exactly what changed in your model.

Use one schema to compare immutable C# models, show changes in trees and tables, and [generate multilingual reports](https://immutive.github.io/Immutive/StructuralView/display/#language). Use the same schema to [edit a draft](https://immutive.github.io/Immutive/StructuralView/editing/) and [validate input](https://immutive.github.io/Immutive/StructuralView/editing/#validate) without changing the original.

Use a list of points to define a schema, [select a point by ID](https://immutive.github.io/Immutive/StructuralView/selection/) and [compare snapshots](https://immutive.github.io/Immutive/StructuralView/comparison/).

## Try the stable release

Download the Core package from [GitHub Release 1.2.0](https://github.com/Immutive/Immutive/releases/tag/structuralview/v1.2.0) into `./packages`. Follow the guide to [compare orders](docs/package-usage.md) or [use separate model and application projects](skills/structuralview/SKILL.md). See [compatibility and migration](docs/compatibility.md) before upgrading.

Core alone supports comparison. Keep the StructuralView packages you use at the same version. For Validation, place Core, Validation and [Immutive.Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0), the minimum supported version, in the same folder. You can also [use Invariants on its own](src/Immutive.Invariants/README.md).

See the [Core 1.2.0 quality report](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView-1.2.0) for release checks. [Invariants quality evidence](https://immutive.github.io/Immutive/Invariants/#quality) covers generated size, build cost and test scope for each version.

## Try the development build

Compare two lists of points by ID. The [sample ZIP](https://immutive.github.io/Immutive/StructuralView/next/sample.zip) includes the model and the matching source projects. Extract it, then run this command from the extracted folder with the .NET 10 SDK or the .NET 11 SDK with the .NET 10 runtime.

```sh
dotnet run --project website/quickstart
```

Only X changes. Point A moves from 10 to 15 and B from 20 to 25. [Read the full program](https://immutive.github.io/Immutive/StructuralView/next/guide/#run).

[Run the site locally](website/operations.md) · [Project status](https://github.com/Immutive/Immutive/issues/8)

## Version history

[Core 0.4.0](https://www.nuget.org/packages/Immutive.StructuralView/0.4.0) is unlisted. For existing projects, see the [archived setup](https://github.com/Immutive/Immutive/blob/3711fc43d00c30c4c8c84c72120580f08016d2ec11098110296c7c6cccc3ad03/docs/overview.md#install-the-published-version), [source build](https://github.com/Immutive/Immutive/blob/3711fc43d00c30c4c8c84c72120580f08016d2ec11098110296c7c6cccc3ad03/docs/overview.md#build-the-package-from-source) and [v0 guides](docs/README.md).

[MIT License](LICENSE) · Copyright (c) 2026 Immutive
