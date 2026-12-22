# Find public members that need examples

[日本語](README.ja.md) · [Public types](../../docs/public-types.md) · [Verification](../../docs/verification.md)

To find an overload that appears only in tests, run the following from the repository root. Open `artifacts/api-usage/members.tsv`, filter `status` to `test-only` and follow the file and line in `test`.

```sh
dotnet run --project eng/ApiUsage -c Release
```

The tool builds the consumers in `examples/`, `samples/`, `site/` and `tests/` for their declared targets. It reads IL and portable PDBs from the Release build. **A static call site does not prove that a path ran.** Run the relevant example and check its result separately.

| `status` | Evidence for this member |
|---|---|
| `sample` | A direct call mapped to source in an example or site project |
| `test-only` | Direct calls mapped only to tests, including site assemblies ending in `.Tests` |
| `other-only` | Only generated or unmapped calls, attribute constructors, method pointers or metadata tokens |
| `none` | No reference detected in these assemblies |

`members.tsv` shows one location per category. `references.tsv` lists the distinct locations, projects, target frameworks and kinds of evidence. `assemblies.tsv` lists all scanned outputs. Linked files count in the project that compiled them. A member used on two targets counts once.

The inventory includes each public method declared by a public type in `Immutive.StructuralView.dll`, including constructors, operators and synthesized record members. A property's getter and setter (including `init`) count separately. The tool matches the receiver definition, method name, generic arity, parameter types and return type. `!0` is the first type parameter of the declaring type and `!!0` the first of the method. Different instantiations count once per overload.

Direct calls use `call`, `callvirt`, `newobj` or `jmp`. PDB locations in `obj/` or `.g.cs` count as generated. The location can point to the start of a whole statement. Named attribute arguments, fields, enum constants and helpers generated into the consumer are outside the inventory. Reflection, actual virtual dispatch, visitor implementations, code compiled at runtime and calls optimized away can escape detection. A missing reference warrants review before drawing conclusions about use.

To rescan unchanged build outputs or check the scanner with [small isolated projects](check.py), run the corresponding command below. After editing source, use the first command on this page to rebuild.

```sh
dotnet run --project eng/ApiUsage -c Release -- --existing
python3 eng/ApiUsage/check.py
```
