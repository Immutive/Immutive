# StructuralView

**Define once. View anywhere.**

[日本語](README.ja.md) · [Website](https://immutive.github.io/StructuralView/) · [Guides](https://immutive.github.io/StructuralView/docs/) · [Playground](https://immutive.github.io/StructuralView/playground/)

StructuralView lets you select, read and compare fields in immutable, acyclic .NET objects. Track order lines by ID and use the same comparison for trees, tables and reports.

<details>
<summary>Watch the 12-second demo</summary>

![Edit the price, select quantity, view the tree in Japanese and switch to Markdown.](site/assets/media/playground.gif)

</details>

## Install the published version

Use the .NET 10 or 11 SDK for **v0.3.0**. Download [Immutive.StructuralView.0.3.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.3.0/Immutive.StructuralView.0.3.0.nupkg) into a `packages` folder in your project directory. Leave it unopened and run this command from the project directory.

```sh
dotnet package add Immutive.StructuralView --version 0.3.0 --source ./packages
```

This command uses only the local folder. [Keep other NuGet sources](https://immutive.github.io/StructuralView/docs/overview/#install-the-published-version) if your project also restores packages from elsewhere.

[v0.3.0 console example](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.md) · [Release notes and downloads](https://github.com/Immutive/StructuralView/releases/tag/v0.3.0)

This branch targets **development version `0.4.0-alpha.1`**. [Build from source](https://immutive.github.io/StructuralView/docs/overview/#build-the-package-from-source) · [Offline guides](docs/README.md) · [Run the site locally](site/README.md) · [Project status](https://github.com/Immutive/StructuralView/issues/16)

[MIT License](LICENSE) · Copyright (c) 2026 Immutive
