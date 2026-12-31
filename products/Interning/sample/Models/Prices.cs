using Immutive.Interning;

namespace Catalog;

[Internable]
public sealed partial record Price(string Currency, decimal Amount);

[Internable]
public sealed partial record Quote(string Code, Price Price);
