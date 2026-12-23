# ImmutabilityAnalyzer — P0

[日本語](README.ja.md)

This prototype checks the instance fields of types marked with `[Immutable]`.

- **IMM001** detects writable instance fields, including auto-property backing fields and private caches. It also detects arrays, List, Dictionary and HashSet reachable through inspected fields.
- **IMM002** covers unknown types, unsealed classes, unverified base types, unconstrained type parameters and the depth limit. A read-only interface does not prove ownership. IMM001 takes precedence if the analyzer also finds mutable state.
- The prototype recognizes int, decimal, bool, string, DateOnly and enums. It recursively checks elements of Nullable and ImmutableArray and follows marked sealed classes whose base is object. It stops at a type already on the current path. This does not guarantee acyclic instances.
- Static state, the purity of computed properties, unsafe operations, ownership, comparers and thread safety are outside the scope of this check. A clean result does not prove immutability.

## Run the probe

From `products/Immutability/`, run the probe on either target framework. It loads five repository fixtures as source code. For the three additional fixtures, it isolates the declarations, removes unrelated attributes and marks selected types in memory. The product models remain unchanged.

```sh
dotnet run --project eng/poc-imm -c Release -f net10.0
dotnet run --project eng/poc-imm -c Release -f net11.0
```
