# Immutive.StructuralView 1.2.0

**Define once. View anywhere.**

[日本語](README.ja.md) · [English guides](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/README.md)

See exactly what changed in your model.

Compare selected fields on immutable, acyclic .NET objects. Track order line 7 by ID even when the lines move, then export the same changes as Markdown, HTML, JSON or XML.

The package includes the .NET 10 library and the C# 14 source generator. GitHub links point to this package’s source. The [online guides](https://immutive.github.io/Immutive/StructuralView/docs/) cover the latest verified build.

The examples install Core from a `.nupkg` in `./packages`.

Both DLLs embed debug symbols for Source Link. When upgrading from v0.3.0, review comparison IDs and duplicate enum keys. Update all readers before saving individual enum keys. For v0.2.0, rebuild the model and its consumers together.

- [Compare orders locally](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/package-usage.md) · [Use separate model and application projects](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/skills/structuralview/SKILL.md) · [Quick start](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/quick-start.md)
- [Selection diagram](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/order-view.svg) · [Schemas and trees](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/views.md)
- [Compatibility and upgrades](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/compatibility.md) · [Upgrade from v0.1.0](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/upgrade-0.2.md) · [Restore saved selections](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/restart.md)

[Quality report for 1.2.0](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView-1.2.0)

## Example

[Source](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/Program.cs) · [English HTML](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/order.html) · [Japanese Markdown](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/order.md)

## License

[MIT License](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/LICENSE) · Copyright (c) 2026 Immutive

The package includes the full license in `LICENSE`.
