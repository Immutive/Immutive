# Package and agent usage

[日本語](../ja/package.md) · [README](../../README.md)

## Runtime package

The package ID, assembly name, and root namespace are `Immutive.ValueCollections`. It contains `netstandard2.0` and `net10.0` assets, runtime XML documentation, the VC001 and VC002 analyzer, English/Japanese documentation, and the agent skill. See [supported environments](compatibility.md) for the runtime and compiler matrix.

## Install a release

Download the `.nupkg` and `SHA256SUMS` from the selected [GitHub Release](https://github.com/Immutive/ValueCollections/releases). Verify the checksum, then place the archive in a local package directory. Register that directory as a NuGet package source and add the exact release version:

```bash
dotnet nuget add source /absolute/path/to/packages --name ImmutiveReleases
dotnet add package Immutive.ValueCollections --version RELEASE_VERSION
```

Replace the directory and `RELEASE_VERSION` with the actual values. Keep nuget.org or another source for the package's declared dependencies. A GitHub Release download URL is not itself a NuGet feed. On Visual Studio, the same local directory can be added under NuGet Package Manager > Package Sources.

The [release workflow](releasing.md) validates the package on modern .NET and Windows .NET Framework before attaching it to a versioned GitHub Release. Development packages are produced by `python3 eng/validate.py` and retained as CI artifacts.

The source and package use Apache-2.0. The archive includes `LICENSE` and `NOTICE`, and its NuGet license expression is `Apache-2.0`.

## Analyzer

VC001 is a warning. Projects that require this diagnostic as an error can set `dotnet_diagnostic.VC001.severity = error` in their .editorconfig. The analyzer detects built-in reference equality on statically identifiable value collections; it does not analyze dynamic runtime values.

VC002 is an informational diagnostic for discarded immutable update calls on library collection types and library-owned update extensions (including direct conditional calls). Retain the returned snapshot (`values = values.Add(item)`), or use an explicit discard (`_ = values.Add(item)`) when intentional. Builder mutations, calls via standard immutable interface types, ref/out methods and external methods/extensions are not analyzed by this rule. Set `dotnet_diagnostic.VC002.severity = warning` or `error` in .editorconfig if desired. The analyzer does not prove exclusive ownership or deep immutability.

## Bundled skill

Read `skills/immutive-valuecollections/SKILL.md` inside the restored package, along with its adjacent references. Select the copy belonging to the project's resolved package version.

Agents with package discovery can inspect `obj/project.assets.json` and the NuGet global-packages directory. The optional `dotnet-inspect` tool can list skills in a project; `dotnet-package-skills install` can copy package skills into `.agents/skills`. Configure discovery for the agent in use and update installed copies when changing the package version. Restore does not automatically register skills with every agent.

The package has no build target that silently copies instructions into the consuming repository.

Format and delivery references:

- [Agent Skills specification](https://agentskills.io/specification): “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/): “updated skills can be co-located with updated binaries.”

## Validation

The harness verifies the actual archive's identity, runtime XML, analyzer placement, and bundled skill bytes. It builds and runs an isolated consumer with that archive, and builds deliberately incorrect reference-comparison and discarded-update samples that must report VC001 and VC002 respectively. Passing compilation alone is not treated as proof that an analyzer loaded.
