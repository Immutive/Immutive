# Verify a package against its source

[日本語](distribution.ja.md) · [All guides](README.md)

The Core package `Immutive.StructuralView` includes the .NET 10 runtime DLL and XML documentation, the source generator DLL, README, LICENSE and NuGet metadata. The generator uses Microsoft.CodeAnalysis.CSharp 4.14.0 at build time with `PrivateAssets="all"`. The package omits Roslyn DLLs and sources and needs no additional runtime packages. When build dependencies or package contents change, review redistribution terms and required notices again.

Run the [verification steps](verification.md) from a Git checkout. The [package checker](../eng/verify_distribution.py) opens the actual nupkg.

- It checks the list of files, duplicate entries, package ID and version, author, repository, commit and dependencies. It compares both DLLs and the XML documentation byte for byte with the build output.
- Both DLLs contain a portable PDB. The [symbol reader](../eng/SourceLink/Program.cs) checks its identifier against CodeView and verifies the checksums of the embedded generated sources.
- The checker compares the packaged English and Japanese READMEs with their source templates, including [the English original](../src/StructuralView/README.md).

## Try a local development build

The v0.4.0 release contains Core alone. To try validation, editing and UI support in development, check out the commit to test and run this command at the repository root. Choose a directory that does not exist yet. The Source Link check fails if the C# or Razor sources differ from that commit.

```sh
python eng/dev.py check packages --output artifacts/packages
```

The [package checks](../eng/package_set.py) build seven files with one prerelease version in dependency order. Core comes first, followed by `Immutive.Invariants`, `Validation`, `Editing`, `Blazor`, `WinForms` and `Wpf`. They check dependencies, XML documentation and source commit and compile generated code with each package as the only direct reference. Running the desktop UI checks requires Windows.

The [Release build](../src/Directory.Build.props) embeds portable PDBs in all seven runtime DLLs and both generator DLLs. The checks read each DLL from its nupkg and verify CodeView, the Source Link commit, the paths and contents of C# and Razor files, and the embedded generated sources. In temporary development builds only generated C# can use the project's directory under `/_1/obj/`. Shared sources are checked against the same Git commit.

To generate factories that enforce model invariants, reference `Immutive.Invariants` alone. It includes the generator and analyzer and has no dependency on StructuralView Core. Core alone does not install Invariants.

Reference `Immutive.StructuralView.Validation` to validate a model against a schema or `Immutive.StructuralView.Editing` to edit it. In the UI project, reference the corresponding adapter. Add the output directory as a NuGet source and use the version printed at the end of the command throughout the application. Validation depends on Core and Invariants and brings in both generators. Microsoft packages for Blazor or Windows are available from NuGet.org.

## Check the unpublished 1.0.0 candidate

Run [Unpublished candidate](../.github/workflows/candidate.yml) on the commit under review. Linux builds seven packages once using version 1.0.0 and checks their symbols. The workflow keeps the packages as a temporary test artifact for 14 days. It leaves the project version and tags unchanged and does not publish to NuGet, Releases or Pages.

Read the [per-package candidate checks](../eng/candidate-quality.md) from the same run. The mixed-version check also exercises an unchanged client with a newer Invariants runtime built from the same source. This rehearsal does not establish compatibility with a published version.

For a local run, start in a clean checkout on Linux x64. Use a new directory. Copy all seven files to the same path in a Windows checkout of the **same commit**. Replace `HASH` with the SHA-256 of the entire list printed by `pack`. Each check compares the seven files with that list and verifies their source commit before use.

```sh
python eng/dev.py check candidate pack --feed artifacts/candidate
python eng/dev.py check candidate apps --feed artifacts/candidate --sha256 HASH
python eng/dev.py check candidate website --feed artifacts/candidate --sha256 HASH
python eng/dev.py check candidate desktop --feed artifacts/candidate --sha256 HASH
```

- **Linux x64**. `apps` runs the SDK 10 consumer, guide examples, generated factories, editing and Blazor rendering on .NET 10 and 11, and the Core Native AOT examples. Prepare [Chromium](../website/operations.md) for `website`. This builds both languages with exact package references and checks the restored files, API reference, sample ZIP and browser behavior.
- **Windows**. `desktop` exercises WinForms, WPF and the clipboard on .NET 10 and 11.

The `apps` job checks generator usage and misuse, including the analyzer delivered through Editing. It measures row queries, conversion and Blazor rendering. The [Core comparison](../eng/paired/run.py) measures generated, reflection and selected views from the same nupkg. Once the candidate is ready, run `python eng/paired/run.py artifacts/candidate/Immutive.StructuralView.1.0.0.nupkg --external` manually to compare it with four external libraries. Compare time and allocations only for matching results. See `artifacts/paired` for inputs, results and exclusions. The [broader benchmark](../benchmarks/Competitors/README.md) builds from source separately.

To try the candidate on Windows, extract the entire ZIP whose name starts with `candidate-DesktopPlayground-win-x64-` from that run. Check the commit and list digest in `BUILD.txt`, then start `DesktopPlayground.exe`. All six Immutive runtime DLLs are compared byte for byte with the packages. The app needs neither Blazor nor the build-time generators at runtime. The title shows scaling for each UI and the Windows contrast setting. See [what the automated checks cover](verification.md).

Record the commit, workflow, hashes and remaining manual checks in [#16](https://github.com/Immutive/StructuralView/issues/16). Recheck the actual tagged packages before publication.

## Debug the version you installed

Version 0.4.0 embeds the debug symbols for both the library and the source generator. Enable Source Link in your debugger. If your IDE skips external code, allow stepping into library code. The debugger can fetch the source from GitHub at the recorded commit. Generated files are in the embedded PDB. You do not need a separate symbol package. Local paths are normalized to `/_/src/`, and the CodeView entry contains only the PDB file name.

To inspect a downloaded package, check out its tag and run the following command from the repository root. Place the file in `packages` first.

```sh
python3 eng/verify_source_link.py packages/Immutive.StructuralView.0.4.0.nupkg --online
```

The [Source Link check](../eng/verify_source_link.py) compares the document paths and SHA-256 checksums in each PDB with that commit in Git. The `--online` option also retrieves each referenced source from GitHub and checks its bytes. Standard CI runs the local comparison. The release workflow runs both checks before uploading the package.

## Follow links from the package

A NuGet client can display the README without a checkout. The package therefore uses absolute HTTPS links for both languages. [The build](../src/Directory.Build.props) pins the language links and the GitHub guides to the package commit. NuGet displays `README.md` and the package also includes `README.ja.md`. The English guide index ends in `docs/README.md` and the Japanese index in `docs/README.ja.md`. Both open the documentation for that build, even after the default branch changes.

GitHub Pages follows verified changes on `main`. The current quick start targets **v0.4.0**. Check the version on each page. If development has moved ahead, use the package's pinned links for your release.

The [installation checks](../eng/verify_usage.py) verify both online index URLs and check each versioned link against the matching checkout, including its language. A relative link, a link to `main` or a missing file fails verification. The check runs locally without contacting GitHub.

## Check a downloaded file

Download the nupkg from [GitHub Releases](https://github.com/Immutive/Immutive/releases/tag/structuralview/v0.4.0). Run this command in the download directory, then compare the digest with the SHA-256 in the release notes.

```sh
sha256sum Immutive.StructuralView.0.4.0.nupkg
```

The SHA-256 in the release notes applies to the original GitHub download. NuGet.org adds a repository signature when it publishes a package, so the complete file hash changes. For packages available on NuGet.org, [verify the signature and compare the contents](../eng/README.md#publish-an-existing-release-to-nugetorg). Every file except `.signature.p7s` must match the GitHub download.

In PowerShell, use `Get-FileHash Immutive.StructuralView.0.4.0.nupkg -Algorithm SHA256`. Compare only with the v0.4.0 release notes.

### Verify the v0.2.0 baseline

For the v0.2.0 package used in [manual benchmarks](assurance.md), the SHA-256 is `96a6d5c433bd4abaaf5b0a4dd6de838d0f48762baecba1fa4885612547c59dae`. For other versions, use the digest in the corresponding release notes.

## Check the license

The runtime and generator in this version use the [MIT License](../LICENSE) with the notice `Copyright (c) 2026 Immutive`. Include the copyright and permission notices when distributing copies or substantial portions of the software. The package includes the complete text at its root.

The [package project](../src/StructuralView/StructuralView.csproj) sets the license expression to `MIT`. The [shared build settings](../Directory.Build.props) specify the copyright notice. Verification checks both values in the package metadata and compares the bundled `LICENSE` byte for byte with the original in the repository. The published v0.2.0 package has no license declaration. See the [license decision](https://github.com/Immutive/StructuralView/issues/70).

## Before distribution

Check the README, XML and sample identifiers for personal information.

Once the candidate is ready, compare it with the [latest benchmark record](../benchmarks/README.md#comparisons-with-other-implementations) to see whether the measured behavior has changed. When you need new measurements, follow the [manual procedure](../benchmarks/Competitors/README.md) and link the results from the release record. The distribution workflow skips competitor benchmarks.

## Release StructuralView and Invariants separately

Run `python eng/dev.py check products` to inspect the [product definition](../eng/products.json). Use unpublished tests for 0.x development. Product releases start at v1. First set `InvariantsVersion` and verify the independent `invariants/vX.Y.Z` release. StructuralView uses `Version` and ships Core, Validation, Editing, Blazor, WinForms and Wpf together under `structuralview/vX.Y.Z`. Keep existing tags intact.

Set `invariantsMinimum` to the lowest published Invariants version Validation requires. A new release alone does not raise that floor. For a stable release, verify its tag, quality record, NuGet.org signature and contents, then compile against the verified original. The unpublished rehearsal instead uses isolated 1.0.0 to build the six 1.1.0 packages and restore them from a consumer. The mixed-version test also tries upgrading to 1.0.1. Both use current sources and cannot establish compatibility with past public releases.

For each product, point the tag and empty draft at the verified commit, using the full commit SHA for the draft. Run the [distribution workflow](../.github/workflows/release-package.yml). At approval, compare the run summary's `**SHA-256**` and `**StructuralView quality SHA-256**` or `**Invariants quality SHA-256**` with the attachments and copy them to the release notes. Inspect the version and scope in each ID's `.quality.json`. A check that omits Windows execution or performance provides no evidence for those results.

Approve the GitHub Release and NuGet.org upload separately. Fix the product, version and original digest for each approval. After an interruption, wait for indexing and compare signatures, owners and contents before uploading only missing packages. Normally use 14-day Actions artifacts. Reserve GitHub Packages for an approved RC after checking access and storage.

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
