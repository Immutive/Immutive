# Package and agent usage

[日本語](../ja/package.md) · [README](../../README.md)

## Runtime package

The package ID, assembly name, and root namespace are `Immutive.ValueCollections`. It targets `net10.0` and includes the runtime XML documentation, VC001 analyzer, English/Japanese documentation, and agent skill.

Use the nupkg produced by `python3 eng/validate.py` from a local package source during development. Package publication requires a chosen license and destination. The repository does not automatically publish packages.

VC001 is a warning. Projects that require this diagnostic as an error can set `dotnet_diagnostic.VC001.severity = error` in their .editorconfig. The analyzer detects built-in reference equality on statically identifiable value collections; it does not analyze dynamic runtime values.

## Bundled skill

Read `skills/immutive-valuecollections/SKILL.md` inside the restored package, along with its adjacent references. Select the copy belonging to the project's resolved package version.

Agents with package discovery can inspect `obj/project.assets.json` and the NuGet global-packages directory. The optional `dotnet-inspect` tool can list skills in a project; `dotnet-package-skills install` can copy package skills into `.agents/skills`. Configure discovery for the agent in use and update installed copies when changing the package version. Restore does not automatically register skills with every agent.

The package has no build target that silently copies instructions into the consuming repository.

Format and delivery references:

- [Agent Skills specification](https://agentskills.io/specification): “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/): “updated skills can be co-located with updated binaries.”

## Validation

The harness verifies the actual archive's identity, runtime XML, analyzer placement, and bundled skill bytes. It builds and runs an isolated consumer with that archive, and builds a deliberately incorrect reference-comparison sample that must report VC001. Passing compilation alone is not treated as proof that an analyzer loaded.
