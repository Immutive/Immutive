# Package and agent usage

[日本語](../ja/package.md) · [README](../../README.md)

## Runtime package

The package ID, assembly name, and root namespace are `Immutive.ValueCollections`. It contains `netstandard2.0` and `net10.0` assets, runtime XML documentation, the VC001, VC002 and VC003 analyzer, English/Japanese documentation, and the agent skill. See [supported environments](compatibility.md) for the runtime and compiler matrix.

## Install a release

### NuGet.org (recommended)

Add the stable [Immutive.ValueCollections package](https://www.nuget.org/packages/Immutive.ValueCollections), for example:

```bash
dotnet add package Immutive.ValueCollections --version 1.0.1
```

Use the project's normal NuGet.org package source. In Visual Studio, select nuget.org in the NuGet Package Manager, search for `Immutive.ValueCollections`, and select the intended stable version. The NuGet.org package owner is `Immutive`.

### GitHub Release archive

Download the `.nupkg` and `SHA256SUMS` from the selected [GitHub Release](https://github.com/Immutive/ValueCollections/releases). Verify the checksum, then place the archive in a local package directory. Register that directory as a NuGet package source and add the exact release version:

```bash
dotnet nuget add source /absolute/path/to/packages --name ImmutiveReleases
dotnet add package Immutive.ValueCollections --version RELEASE_VERSION
```

Replace the directory and `RELEASE_VERSION` with the actual values. Keep nuget.org or another source for the package's declared dependencies. A GitHub Release download URL is not itself a NuGet feed. On Visual Studio, the same local directory can be added under NuGet Package Manager > Package Sources.

The [release workflow](releasing.md) validates the package on modern .NET and Windows .NET Framework before attaching it to a versioned GitHub Release. Stable NuGet.org releases are promoted from those archives without rebuilding. The public feed is checked for ownership, signature, matching contents, Source Link, and isolated consumer execution. NuGet.org adds a repository signature, so the archive checksum for the GitHub Release is not the checksum of the signed public-feed package. Development packages are produced by `python3 eng/validate.py` and retained as CI artifacts.

The source and package use Apache-2.0. The archive includes `LICENSE` and `NOTICE`, and its NuGet license expression is `Apache-2.0`.

## Debug library source code

The runtime assemblies for both target frameworks and the analyzer assembly contain embedded Portable PDBs, with Source Link pointing to the exact Git commit used to build them. No separate symbol package is required.

In Visual Studio, open Tools > Options > Debugging > General, disable Just My Code and enable Source Link support. Step into a library call (F11), or check the Modules window for symbol status. See [Source Link debugging](https://learn.microsoft.com/en-us/visualstudio/debugger/how-to-improve-diagnostics-debugging-with-sourcelink).

The corresponding GitHub commit must be accessible. Release optimizations can affect stepping and the availability of local variables. Embedding debug symbols does not disable optimization.

## Analyzer

VC001, VC002 and VC003 are errors by default. VC001 was a warning in version 1.0.0; upgrading may require correcting built-in reference comparisons. Use `ReferenceEquals` for intentional identity comparisons. The analyzer detects built-in reference equality on statically identifiable value collections; it does not analyze dynamic runtime values.

VC002 is an error for discarded immutable update calls on library collection types and library-owned update extensions (including direct conditional calls). Retain the returned snapshot (`values = values.Add(item)`), or use an explicit discard (`_ = values.Add(item)`) when intentional. Builder mutations, calls via standard immutable interface types, ref/out methods and external methods/extensions are not analyzed by this rule. VC003 detects directly discarded results of library snapshot creation and conversion (`Build`, `ToValue*`, collection factory methods) and `ToBuilder`. Keep the result or explicitly discard it when intentional. Direct constructor expressions, `MoveToImmutable`, `UnsafeMoveFrom`, ref/out methods and external methods are not diagnosed by VC003. The analyzer does not prove exclusive ownership or deep immutability. Standard .editorconfig diagnostic settings remain available (for example, `dotnet_diagnostic.VC001.severity = warning` for migration); explicit correct usage is preferred.

## Bundled skill

Read `skills/immutive-valuecollections/SKILL.md` inside the restored package, along with its adjacent references. Select the copy belonging to the project's resolved package version.

Agents with package discovery can inspect `obj/project.assets.json` and the NuGet global-packages directory. The optional `dotnet-inspect` tool can list skills in a project; `dotnet-package-skills install` can copy package skills into `.agents/skills`. Configure discovery for the agent in use and update installed copies when changing the package version. Restore does not automatically register skills with every agent.

The package has no build target that silently copies instructions into the consuming repository.

Format and delivery references:

- [Agent Skills specification](https://agentskills.io/specification): “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/): “updated skills can be co-located with updated binaries.”

## Validation

The harness verifies the actual archive's identity, runtime XML, analyzer placement, and bundled skill bytes. It builds and runs an isolated consumer with that archive, and builds deliberately incorrect reference-comparison, discarded-update and discarded-creation samples that must fail with their expected VC001, VC002 or VC003 error without severity overrides or warnings-as-errors. Passing compilation alone is not treated as proof that an analyzer loaded.
