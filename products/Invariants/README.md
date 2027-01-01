# Immutive.Invariants

[日本語](README.ja.md)

Invariants creates models only when their values satisfy your rules. For example, reject a delivery window that ends before it starts.

Download the `.nupkg` from [GitHub Release 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0). Follow the [installation and example](../StructuralView/src/Immutive.Invariants/README.md) to try the generated `Create` and `TryCreate` methods without StructuralView.

[Find the nearest acceptable order quantity](../StructuralView/src/Immutive.Invariants/README.md#find-the-nearest-order-quantity) with the same `TryCreate` rules. The example checks four quantities and suggests 39 for a request of 41. With a limit of three checks the answer is still unknown. This build also lets you compare two versions of a rule on synthetic test inputs.

[Check rules for one changed field](../StructuralView/src/Immutive.Invariants/README.md#check-rules-for-one-changed-field) with the optional 1.2.0 generator. Run the full factory before accepting a model.

In 1.3.0, [check incomplete input](../StructuralView/src/Immutive.Invariants/README.md#check-incomplete-input) and read the integer bounds of a range violation. Only a complete valid proposal yields a model.

In 1.4.0, [find conflicting rules](../StructuralView/src/Immutive.Invariants/README.md#find-conflicting-rules) before running the application. INV005 reports a group of integer comparisons that cannot all pass.

In 1.5.0, [analyze a range of inputs](../StructuralView/src/Immutive.Invariants/README.md#analyze-valid-inputs-and-changes) to see which orders stop fitting when inventory changes. The optional tool calls the factory in a trusted build and shows valid examples and reasons for rejection.

In 1.6.0, [find a witness or a minimal conflict](../StructuralView/src/Immutive.Invariants/README.md#find-a-witness-or-a-minimal-conflict) across large integer ranges. For a fully reserved item, see why no quantity meets both the order minimum and the stock limit. Unsupported rules and interrupted searches leave the result open.

In 1.7.0, [check shipments from two warehouses with Z3](../StructuralView/src/Immutive.Invariants/README.md#check-shipments-from-two-warehouses-with-z3) when the default search runs out of budget. Only the optional tool can launch a separately installed Z3, and only when explicitly requested. Library and build dependencies are unchanged.

In 1.8.0, [check prices and approvals on an order](../StructuralView/src/Immutive.Invariants/README.md#check-prices-and-approvals-on-an-order). Add `--finite` to `--solve` and specify each input. The tool runs your existing C# rules, including rounding and branches by payment method.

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
