# Probing the observation boundary

Use .NET 11 and trusted local checkouts and packages only. The runner loads each analyzer and its marker generator. It compiles the extracted examples in memory and runs the original bodies and the two adaptations. It never edits a product or enumerates a user data source. Run from this directory in the investigation checkout.

```sh
dotnet run -c Release -- ../../../.. /path/to/Immutive.Purity.1.0.0-beta.4.nupkg /path/to/Immutive.Purity.1.0.0-beta.5.nupkg
```

Each experiment keeps `PureByDefault` on. The Immutability marker generator supplies declarations. Purity checks storage itself. The Immutability analyzer does not run. The harness selects the .NET 6 or newer branch of `Compatibility.cs` and references the installed .NET 11 runtime. The two reduced containing classes omit unrelated members. Keep these checks separate from the full project census.

## Catalog names

`CatalogPlan.NamespacePrefix` and the one-argument `Qualify` come from StructuralView. Their inputs and encoder are the original `FieldReference.cs` and `FieldPathEncoding.cs`. The adapter passes a string to `Prefix`. It still evaluates the prefix before reading the local ID. An exception in the encoder must remain visible. The runtime checks compare each implementation against the same expected output or exception for ASCII, a Japanese identifier containing slash and percent, an unmatched UTF-16 surrogate, and a null reference.

Without an immutability declaration, beta.4 reports PURE003 for both original methods and the adapter. Beta.5 reaches the possible exception (PURE002) in `NamespacePrefix` and the adapter. `Qualify` still passes a whole `CatalogId` to another method, so PURE003 remains. With `ImmutableByDefault`, the storage check can follow the entire reference graph, and both versions report PURE002 on all three.

Separate analyzer-only cases enable `ImmutableByDefault`, allow writes to the stored names, insert a clock read in the getters, restore the source and remove the opt-in. A mutable property must prevent verification. The clock case uses explicit readonly storage so that the input passes structural inspection and the getter must produce an effect finding. An exploratory C# 14 version using the contextual `field` keyword stopped earlier with PURE003 in beta.4. That result established no property of the getter body.

## Collection capacity

The original `OrderedMap.GetInitialCapacity` uses ValueCollections' `CollectionCompatibility.TryGetCount`. The adapter keeps the count queries outside `Capacity(bool, int)`. Only that scalar calculation verifies without a diagnostic. The adapter, the original method, and a control that calls LINQ `Count()` all need an unknown finding.

The runtime checks compare the return value or exception and the exact sequence of calls. An object implementing both collection interfaces reports different counts. The read-only count must win, even when it throws. A collection-only object exercises the fallback. An input without a known count must give zero without requesting an enumerator. The deliberate `Count()` replacement on that input must request an enumerator and throw. Null still reaches the original null check.
