# Developing Immutive.Invariants

[日本語](README.ja.md)

Invariants creates models only when their values satisfy your rules. For example, a delivery window can require its end to be later than its start. See the [package example](../StructuralView/src/Immutive.Invariants/README.md).

## Run the contracts

Install Python 3.10 or later, the .NET SDK selected by [global.json](../StructuralView/global.json) and the .NET 10 and 11 runtimes. From this directory, run the runtime and generator contracts in isolation.

```sh
python eng/ci.py
```

The command builds and runs the Release tests for both targets in a temporary directory. A failed build or test stops the command.

## Work outside the monorepo

Choose a new directory. This example uses a sibling of the checkout.

```sh
python eng/ci.py --export ../../../Invariants-work
cd ../../../Invariants-work
python eng/ci.py
```

The exported tree contains the runtime, generator, contract tests and their build inputs. Edits stay in this tree. Apply changes to the [tracked sources](../StructuralView/src) and [tests](../StructuralView/tests/InvariantsContracts) before submitting them. Shared files in `src/Inputs` affect both products.

## Verification scope

NuGet packaging and Source Link checks use the tracked project paths in StructuralView. Its CI also tests Invariants with Editing. An isolated contract run does not cover these checks.
