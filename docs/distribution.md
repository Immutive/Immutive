# Verify a package against its source

[日本語](distribution.ja.md) · [All guides](README.md)

The package includes the .NET 10 runtime DLL and XML documentation, the source generator DLL, README, LICENSE and NuGet metadata. The generator uses Microsoft.CodeAnalysis.CSharp 4.14.0 at build time with `PrivateAssets="all"`. The package omits Roslyn DLLs and sources and needs no additional runtime packages. When build dependencies or package contents change, review redistribution terms and required notices again.

Run the [verification steps](verification.md) from a Git checkout. The [package checker](../eng/verify_distribution.py) opens the actual nupkg.

- It checks the list of files, duplicate entries, package ID and version, author, repository, commit and dependencies. It compares both DLLs and the XML documentation byte for byte with the build output.
- Release builds normalize paths in debug data. The CodeView entry in each DLL points to a PDB path starting with `/_/src/`. The package does not include the PDB itself.
- The checker compares the packaged README with its [source template](../src/StructuralView/README.md).

## Follow links from the package

A NuGet client can display the README without a checkout. The package therefore uses absolute HTTPS links for both languages. For example, [the build](../src/StructuralView/StructuralView.csproj) replaces `/blob/main/` in the template with the commit recorded in the package. The English guide index ends in `docs/README.md` and the Japanese index in `docs/README.ja.md`. Both open the documentation for that build, even after the default branch changes.

The [installation checks](../eng/verify_usage.py) open the packaged README, check the language of each guide link and look up its destination in the matching checkout. A relative link, a link to `main` or a missing file fails verification. The check runs locally without contacting GitHub.

## Check a downloaded file

Download the nupkg for your version from [GitHub Releases](https://github.com/Immutive/StructuralView/releases). For v0.2.0, run this command in the download directory.

```sh
sha256sum Immutive.StructuralView.0.2.0.nupkg
```

In PowerShell, use `Get-FileHash Immutive.StructuralView.0.2.0.nupkg -Algorithm SHA256`. The SHA-256 for v0.2.0 is `96a6d5c433bd4abaaf5b0a4dd6de838d0f48762baecba1fa4885612547c59dae`. Compare the result with the [value used by CI](../.github/workflows/verify.yml). For a different version, use the digest in its release notes.

## Check the license

The runtime and generator in this version use the [MIT License](../LICENSE) with the notice `Copyright (c) 2026 Immutive`. Include the copyright and permission notices when distributing copies or substantial portions of the software. The package includes the complete text at its root.

The [package project](../src/StructuralView/StructuralView.csproj) sets the license expression to `MIT`. The [shared build settings](../Directory.Build.props) specify the copyright notice. Verification checks both values in the package metadata and compares the bundled `LICENSE` byte for byte with the original in the repository. The published v0.2.0 package has no license declaration. See the [license decision](https://github.com/Immutive/StructuralView/issues/70).

## Before distribution

Check the README, XML and sample identifiers for personal information.

Once the candidate is ready, compare it with the [latest benchmark record](../benchmarks/README.md#comparisons-with-other-implementations) to see whether the measured behavior has changed. When you need new measurements, follow the [manual procedure](../benchmarks/Competitors/README.md) and link the results from the release record. The distribution workflow skips competitor benchmarks.

## Build a candidate from a tag

The [distribution workflow](../.github/workflows/release-package.yml) requires release approval, an existing tag pointing at a verified commit and an empty draft release with the same tag. Tags follow the form `v` plus three dot-separated integers, such as `v0.2.0`. The workflow rejects development suffixes such as `-alpha.1`.

1. The [packaging script](../eng/pack.py) checks the clean working tree, tagged commit, package version and metadata. It builds the package once.
2. Separate applications consume that exact file on .NET 10, .NET 11 and Linux x64 Native AOT. The script checks their results and verifies that the package SHA-256 stays the same throughout testing.
3. The workflow rechecks the remote tag and draft, then attaches the verified file. It never overwrites an asset. Find the SHA-256 in the workflow summary.
4. Publication is a separate decision. After publication, download the file and compare its SHA-256 with the recorded digest.
