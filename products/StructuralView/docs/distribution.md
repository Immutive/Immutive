# Verify a package against its source

[日本語](distribution.ja.md) · [All guides](README.md)

The Core package `Immutive.StructuralView` includes the .NET 10 runtime DLL and XML documentation, the source generator DLL, README, LICENSE and NuGet metadata. The generator uses Microsoft.CodeAnalysis.CSharp 4.14.0 at build time with `PrivateAssets="all"`. The package omits Roslyn DLLs and sources and needs no additional runtime packages. When build dependencies or package contents change, review redistribution terms and required notices again.

Run the [verification steps](verification.md) from a Git checkout. The [package checker](../eng/verify_distribution.py) opens the actual nupkg.

- It checks the list of files, duplicate entries, package ID and version, author, repository, commit and dependencies. It compares both DLLs and the XML documentation byte for byte with the build output.
- Both DLLs contain a portable PDB. The [symbol reader](../eng/SourceLink/Program.cs) checks its identifier against CodeView and verifies the checksums of the embedded generated sources.
- The checker compares the packaged English and Japanese READMEs with their source templates, including [the English original](../src/StructuralView/README.md).

## Try a local development build

To try a local build, check out the commit to test. From `products/StructuralView`, choose a new output directory and run the following command.

```sh
python eng/dev.py check packages --output artifacts/packages
```

The [package checks](../eng/package_set.py) build seven files with one prerelease version in dependency order. Core comes first, followed by `Immutive.Invariants`, `Validation`, `Editing`, `Blazor`, `WinForms` and `Wpf`. They check dependencies, XML documentation and source commit and compile generated code with each package as the only direct reference. Running the desktop UI checks requires Windows.

The [Release build](../src/Directory.Build.props) embeds portable PDBs in all seven runtime DLLs and both generator DLLs. The checks read each DLL from its nupkg and verify CodeView, the Source Link commit, the paths and contents of C# and Razor files, and the embedded generated sources. In temporary development builds only generated C# can use the project's directory under `/_1/obj/`. Shared sources are checked against the same Git commit.

To generate factories that enforce model invariants, reference `Immutive.Invariants` alone. It includes the generator and analyzer and has no dependency on StructuralView Core. Core alone does not install Invariants.

Reference `Immutive.StructuralView.Validation` to validate a model against a schema or `Immutive.StructuralView.Editing` to edit it. In the UI project, reference the corresponding adapter. Add the output directory as a NuGet source and use the version printed at the end of the command throughout the application. Validation depends on Core and Invariants and brings in both generators. Microsoft packages for Blazor or Windows are available from NuGet.org.

## Rehearse 1.3.0 without publishing

From the monorepo root, run the checks below in a clean checkout with the same build settings as CI. Use a new feed directory. These commands create no tags and upload no packages.

```sh
export CI=true ContinuousIntegrationBuild=true
python3 -B eng/integrate.py --feed artifacts/local-feed
python3 -B eng/mixed_trial.py --feed artifacts/local-feed
python3 -B eng/release_route.py rehearse --commit "$(git rev-parse HEAD)" --feed artifacts/local-feed
```

The integration run uses the package lists in `eng/products.json` at the repository root to check Source Link and consumer behavior across products. Only the six StructuralView packages share this release version. The mixed-version check exercises Validation with the published Invariants 1.0.0 minimum and a newer version built during the same integration run.

## Debug the version you installed

Core embeds the debug symbols for both the library and the source generator. Enable Source Link in your debugger. If your IDE skips external code, allow stepping into library code. The debugger can fetch the source from GitHub at the recorded commit. Generated files are in the embedded PDB. You do not need a separate symbol package. Paths for source files tracked in Git start with `/_/products/StructuralView/src/`. The CodeView entry contains only the PDB file name.

After publication, check out the tag, place the downloaded file in `products/StructuralView/packages` and run this from `products/StructuralView`.

```sh
python3 eng/verify_source_link.py packages/Immutive.StructuralView.1.3.0.nupkg --online
```

The product release workflow checks Source Link paths and SHA-256 checksums against the local Git checkout at the release commit. To check that the source files are also accessible on GitHub and match the PDBs, run the [Source Link check](../eng/verify_source_link.py) with `--online` as shown above.

## Follow links from the package

A NuGet client can display the README without a checkout. The package therefore uses absolute HTTPS links for both languages. [The build](../src/Directory.Build.props) pins the language links and the GitHub guides to the package commit. NuGet displays `README.md` and the package also includes `README.ja.md`. The English guide index ends in `docs/README.md` and the Japanese index in `docs/README.ja.md`. Both open the documentation for that build, even after the default branch changes.

Choose the version matching your package in GitHub Pages. The main site follows development. The package links point to the original source commit.

The [installation checks](../eng/verify_usage.py) verify both online index URLs and check each versioned link against the matching checkout, including its language. A relative link, a link to `main` or a missing file fails verification. The check runs locally without contacting GitHub.

## Check a downloaded file

StructuralView 1.3.0 has 13 assets. Each of the six packages has a quality report, and `release.json` lists both sets of files. For example, for Blazor, use the manifest’s `sha256` entry for `Immutive.StructuralView.Blazor.1.3.0.nupkg` and the `quality` entry for `Immutive.StructuralView.Blazor.json`. Match the report’s `id`, `version`, `commit` and `sha256` to that package.

The report records the packaging stage. Its `stage` stays `candidate` and `publication` stays `false` after publication. Follow **release checks** in the release notes to see the subsequent checks on both operating systems and the publication result. A check marked `unverified` has no result in this report. An empty history cannot establish that performance stayed the same.

After publication, get the nupkg from [GitHub Releases](https://github.com/Immutive/Immutive/releases). Compare its digest with the entry for that file in the release notes.

```sh
sha256sum Immutive.StructuralView.1.3.0.nupkg
```

The SHA-256 in the release notes applies to the original GitHub download. NuGet.org adds a repository signature when it publishes a package, so the complete file hash changes. For packages available on NuGet.org, [verify the signature and compare the contents](../eng/README.md#publish-an-existing-release-to-nugetorg). Every file except `.signature.p7s` must match the GitHub download.

In PowerShell, use `Get-FileHash Immutive.StructuralView.1.3.0.nupkg -Algorithm SHA256`. Compare only with the v1.3.0 release notes.

### Verify the v0.2.0 baseline

For the v0.2.0 package used in [manual benchmarks](assurance.md), the SHA-256 is `96a6d5c433bd4abaaf5b0a4dd6de838d0f48762baecba1fa4885612547c59dae`. For other versions, use the digest in the corresponding release notes.

## Check the license

The runtime and generator in this version use the [MIT License](../LICENSE) with the notice `Copyright (c) 2026 Immutive`. Include the copyright and permission notices when distributing copies or substantial portions of the software. The package includes the complete text at its root.

The [package project](../src/StructuralView/StructuralView.csproj) sets the license expression to `MIT`. The [shared build settings](../Directory.Build.props) specify the copyright notice. Verification checks both values in the package metadata and compares the bundled `LICENSE` byte for byte with the original in the repository. The published v0.2.0 package has no license declaration. See the [license decision](https://github.com/Immutive/StructuralView/issues/70).

## Before distribution

Check the README, XML and sample identifiers for personal information.

Once the candidate is ready, compare it with the [latest benchmark record](../benchmarks/README.md#comparisons-with-other-implementations) to see whether the measured behavior has changed. When you need new measurements, follow the [manual procedure](../benchmarks/Competitors/README.md) and link the results from the release record. The distribution workflow skips competitor benchmarks.

## Release StructuralView and Invariants separately

Follow the [product release procedure](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md). For StructuralView, check the six packages, their quality reports, the minimum Invariants version and the bilingual notes at the same commit. Tag only after approval. A GitHub Release does not authorize publication to a registry.

## Build a candidate from a tag

The following steps cover historical tags created before product versioning.

The [distribution workflow](../.github/workflows/release-package.yml) requires release approval, an existing tag pointing at a verified commit and an empty draft release with the same tag. Tags follow the form `v` plus three dot-separated integers, such as `v0.4.0`. The workflow rejects development suffixes such as `-alpha.1`. Set the draft’s `target_commitish` to the full commit SHA referenced by the tag.

1. The [packaging script](../eng/pack.py) checks the clean working tree, tagged commit, package version and metadata. It builds each package once.
2. Separate applications consume the Core file on .NET 10, .NET 11 and Linux x64 Native AOT. The script checks their results and verifies that the package SHA-256 stays the same throughout testing.
3. The workflow rechecks the remote tag and draft, then attaches all checked files and compares them with a fresh download. It never overwrites an asset. Find the SHA-256 in the workflow summary.
4. Publication is a separate decision. After publication, download the file and compare its SHA-256 with the recorded digest.

When the tag contains `eng/quality/policy.json`, the draft also receives the [Invariants quality record](../eng/quality/README.md). Copy the separate `**Invariants quality SHA-256**` line from the summary into the release notes and compare it with the attached JSON. The list of seven nupkg files and the NuGet queue both exclude this record. Never substitute a rebuilt package for the verified file.

Tags with seven packages also run the local installation checks. Copy the `**SHA-256**` line from the workflow summary to the release notes. It hashes the checksum list in the dependency order above. Each line has a lowercase SHA-256, two spaces, the filename and an LF. For historical tags such as v0.4.0 use the Core file digest. If an upload is interrupted, inspect the draft and retry from an empty draft.

Use the following steps with the Core file and its individual SHA-256. Check out the tag with its Git history and build in Release mode. Run the second command once for the draft and again for a fresh download after publication. Set `PACKAGE` to the downloaded file path and `SHA256` to the digest from the packaging workflow. The check runs offline against the tag, build output, embedded Source Link data and README links.

```sh
dotnet build src/StructuralView -c Release
python eng/dev.py check release "$PACKAGE" --sha256 "$SHA256"
```

To migrate an application after verifying the package, [start with your installed version](compatibility.md).
