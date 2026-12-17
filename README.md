# StructuralView

**Define once. View anywhere.**

[日本語](README.ja.md) · [Website](https://immutive.github.io/StructuralView/) · [Guides](https://immutive.github.io/StructuralView/docs/) · [Playground](https://immutive.github.io/StructuralView/playground/)

StructuralView is a .NET library for selecting, comparing and displaying data from immutable, acyclic objects. Define typed fields and matching rules once in C# and reuse them across screens, reports and audit logs.

[Quick start with the release](https://immutive.github.io/StructuralView/docs/quick-start/) · [Follow a reordered line](https://immutive.github.io/StructuralView/playground/?case=48&value=50) · [Explore the schema](https://immutive.github.io/StructuralView/docs/concepts/) · [Is it a fit?](https://immutive.github.io/StructuralView/docs/adoption/)

<details>
<summary>Watch the 12-second demo</summary>

![Edit the price, select quantity, view the tree in Japanese and switch to Markdown.](site/assets/media/playground.gif)

</details>

## Install the published version

Use the .NET 10 or 11 SDK for **v0.4.0**. Download [Immutive.StructuralView.0.4.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.4.0/Immutive.StructuralView.0.4.0.nupkg) into a `packages` folder in your project directory. Leave it unopened and run this command from the project directory.

```sh
dotnet package add Immutive.StructuralView --version 0.4.0 --source ./packages
```

This command uses only the local folder. [Keep other NuGet sources](https://immutive.github.io/StructuralView/docs/overview/#install-the-published-version) if your project also restores packages from elsewhere.

[v0.4.0 console example](https://github.com/Immutive/StructuralView/blob/v0.4.0/docs/package-usage.md) · [Release notes and downloads](https://github.com/Immutive/StructuralView/releases/tag/v0.4.0)

[Upgrade from v0.3.0](https://immutive.github.io/StructuralView/docs/compatibility/#upgrade-from-v030) · [Build from source](https://immutive.github.io/StructuralView/docs/overview/#build-the-package-from-source) · [Offline guides](docs/README.md) · [Run the site locally](site/README.md) · [Project status](https://github.com/Immutive/StructuralView/issues/16)

[MIT License](LICENSE) · Copyright (c) 2026 Immutive
