# Your first order app

[日本語](task.ja.md)

Start with an empty console app targeting .NET 10 or later and use the source generator in `Immutive.StructuralView`. Write an example that saves a typed selection, restores it and uses it without modifying the inputs. The library's standard restore operation must accept your saved string. Your code must also accept the string produced by the library's standard save operation.

- Declare public records `Order(Line[] Lines)` and `Line(int Id, decimal? UnitPrice)`. Apply `[GenerateStructureSchema("trial")]` to `Order`. Use `Id` to match order lines.
- Define `public static class Review` in the global namespace and implement the following two public static methods.
- `string Save(int id)` returns the saved settings for selecting only the unit price of the line with that ID.
- `(int Count, decimal? Price, StructureValueStatus Status) Read(string saved, Order before, Order after)` restores the settings and compares the orders. Return the number of changes, the unit price after the change and its read status. Distinguish a line with a null unit price from a missing line.

The entry point and tests are provided separately. Submit just `Answer.cs` with the declarations above and any required using directives. Keep a copy of your first draft before compiling it. Record which documentation you used and anything that was unclear.
