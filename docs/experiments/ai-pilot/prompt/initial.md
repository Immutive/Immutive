# Two small operations

Implement public static methods on a top-level public static class App in App.cs, global namespace. Contract.cs contains the immutable inputs and reply shapes. .NET 10, implicit usings, nullable enabled, warnings as errors.

```cs
public static Reply<Order> Replace(Order before, ImmutableArray<int> lines, Func<Order,bool> save)
public static Reply<Factory> Apply(Factory before, bool selectA, Func<Factory,bool> save)
```

1. Replace all lines of a single-SKU order, preserving order. Stock is 1..100. Other is units held by *other* orders. Before is valid, including its old reservation (the sum of its Lines). A proposal must contain 1..100 lines, each 1..100 units, and fit in stock alongside Other. Reject default or empty arrays. Quantities are arbitrary Int32. Example: 40 in stock, Other=10, old [5,3]. Replacing by [20,10] succeeds, [20,11] fails.
2. Apply only the selected draft speed (A if selectA else B) and clear that draft to null. Preserve the other draft exactly, even if invalid. A and B are previously accepted speeds in 1..1000. The selected draft is required, containing only ASCII digits (leading zeroes allowed), denoting a speed in 1..1000. Example: (100,110,"120","bad"), select A → (120,110,null,"bad").

For both operations:

- Invalid proposal → Invalid, no calls. A valid proposal calls save exactly once with the complete proposed state, even if its numeric values did not change.
- save returns true → Saved and the proposed state. false → Conflict. An IOException → Failed. Propagate other exceptions. A failed or conflicting save has made no external change. No automatic retry.
- On every non-success return the original state unchanged. No writes to input, no lost drafts. The caller can correct a rejected proposal or retry a transient failure with the returned state.

Keep the implementation self-contained in App.cs. Standard C# and .NET collections are available to every group. Use the assigned validation approach below. Do not access other tasks or files outside your folder. No consultations or external code.
