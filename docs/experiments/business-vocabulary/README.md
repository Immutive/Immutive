[日本語](README.ja.md) · [Research #330](https://github.com/Immutive/Immutive/issues/330) · [Run output](evidence.txt)

# What belongs in one operation called Replace?

An operator wants to change an order to 30 units. The warehouse has 40 units, other orders hold 10, and this order holds 8. Reject 31, keep the 8 reserved, then accept 30 on retry. We defined the [contract](contract.ja.md) first and ran it in C# and Souther.

```csharp
var denied = before.Replace(31);                // InsufficientStock, Current = 8
var retried = denied.State.Replace(30);         // Accepted, Current = 30
```

Both C# implementations support these calls. A single domain verb can carry many rules. Callers still see the outcome they need to choose the next action.

## What vocabulary do we need?

| Distinction | Representation | What would be lost |
|---|---|---|
| Values | Stock, other reservations and the current order together | With 18 reserved, a split of 10 and 8 permits 30. A split of 11 and 7 precludes it. |
| Rules | Ranges and the constraint on total reservations | A stock of 40 could coexist with 41 reserved. |
| Operation | A decision and next state for each prior state and request | Returning stale data on success can preserve every state invariant. |
| Alternatives | Accepted, invalid quantity, insufficient stock | Asking for 8 again and failing to get 31 leave the same state. |
| Naming and composition | Pass the returned state to the next Replace | Each caller would have to reconstruct the release and recovery steps. |

A small set of constructs can express all these distinctions. Group values, choose among alternatives, name functions and compose them. State and outcomes are values. A rule can be a function returning a truth value or violations. An operation has the shape `(state, request) → (outcome, next state)`. Naming rules also lets a tool check which failures a caller handled.

A working application must define where inputs originate, when changes become durable and how failures get back to the user. We exercised input, output and the pure decision here. Acceptance does not establish durability. Examples independently test whether the function meets its purpose. This experiment makes no claim of mathematical minimality for arbitrary programs.

## How much source did we write?

| Business definition | Nonblank lines | Non-whitespace characters |
|---|---:|---:|
| [C#](plain/Allocation.cs) | 21 | 716 |
| [C# with Immutive.Invariants 1.0.0](invariants/Allocation.cs) | 18 | 681 |
| [Souther 0.5.1](souther/allocation.sou) | 14 | 576 |

Whole files include imports and exports, types, construction, constraints, outcomes and the replacement operation. Souther defaults to publishing all declarations and infers construction authority. Invariants generates the constructor and factories. Souther generates Java types, decoders and the operation.

Here Souther used about 20% fewer characters than plain C# and 15% fewer than C# with Invariants. Naming, formatting and API choices affect the counts. The [shared C# driver](Run.cs) including both adapters takes 28 lines and 745 characters. The [Java driver](souther/Run.java) takes 37 lines and 982 characters. The [Souther boundary example](souther/boundary.example) takes 4 lines and 179 characters. The table excludes these files, project setup, generated code and common tests. Application size, speed, construction cost and usability for people or AI remain unmeasured.

## Which mistakes do the tools catch?

Each implementation ran 12,101 independent sessions. All 12,109 observations matched the [expected decisions and resulting states](cases.py). There were 3,467 acceptances, 2,247 invalid quantities, 1,930 shortages and 4,465 rejected initial states. An invalid state stops the session before replacement.

Four sessions have literal expectations. For the rest, we crossed 17 values for each state field, using the signed 32-bit extremes, −1 through 9 and 98 through 101. We tried all 17 requests separately for each valid initial state. The oracle subtracts other reservations from stock. Souther uses 64-bit integers, so the Java driver parses 32-bit inputs before widening them. Unmeasured inputs remain outside this evidence.

[The checks](verify.py) introduce each fault in a temporary copy.

| Injected mistake | C# | C# with Invariants | Souther and Java |
|---|---|---|---|
| Call the private constructor from outside | CS0122 | CS0122 | javac rejects |
| Omit the shortage case at the call site | CS8509 | CS8509 | javac rejects |
| Add a separate order cap and forget to map the reason | Reports a shortage | Reports an invalid quantity | Souther rejects missing `perOrder` with E2015 |
| Use `<` instead of `<=` at capacity | Rejects 30 | Rejects 30 | Rejects 30 |
| Report success but return the old state | Accepts 30, keeps 8 | Accepts 30, keeps 8 | Same, then E1905 with the boundary example |

C# treats warnings as errors. The switch expression suppresses only CS8524 for unnamed enum values. A missing named case still triggers CS8509. Unnamed values obtainable through casts would throw at runtime. The Java switch expression covers the sealed alternatives generated by Souther. Neither driver has a catch-all arm.

Only the cap experiment changes the requirements. Orders above 20 must now report the order limit when 21 would otherwise fit. Souther checks named clauses against the arms of `guard … as … else`. Folding the same cap into `inRange` made the build pass and report an invalid quantity. Naming the rule independently makes the difference.

Static coverage detects omissions. Souther detected the stale result by **executing** the boundary example during compilation. This checks a concrete case.

## Decision for Immutive

Define the distinctions and observable examples first. Express them in C# types and pure functions. Name the higher-level operation once. Name separate rules when users need different remedies. [The follow-up](https://github.com/Immutive/Immutive/issues/331) asks how C# can detect missing mappings. Reconsider dedicated syntax when multiple domains need the same guarantee and C# types and diagnostics struggle to express it. The spike leaves product APIs unchanged.

## Reproduce

We used Linux x64, Python 3.12.14, .NET SDK 10.0.405, Temurin JDK 25.0.5.1, the [Souther 0.5.1 standalone CLI](https://github.com/souther-lang/souther/releases/tag/v0.5.1) and [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0). Set `JAVA_HOME` to the JDK 25 directory. Run these commands here.

```sh
set -eu
tools_dir=$(mktemp -d)
curl -fsSL https://github.com/souther-lang/souther/releases/download/v0.5.1/souther -o "$tools_dir/souther"
chmod +x "$tools_dir/souther"
pkg=Immutive.Invariants.1.0.0.nupkg
curl -fsSL "https://github.com/Immutive/Immutive/releases/download/invariants%2Fv1.0.0/$pkg" -o "$tools_dir/$pkg"
PATH="$tools_dir:$JAVA_HOME/bin:$PATH" python3 -B verify.py "$tools_dir/$pkg"
```

With the downloads in place, use the last line. The script checks both SHA-256 digests before use, includes the standalone CLI on the Java classpath and restores .NET packages from an isolated local feed. Unexpected results or diagnostics fail the run. The `compiled mutant` lines report intentional faults that survived compilation.
