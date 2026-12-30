using System.Collections.Immutable;

public sealed record Order(int Stock, int Other, ImmutableArray<int> Lines);
public sealed record Factory(int A, int B, string? DraftA, string? DraftB);
public enum Status { Invalid, Conflict, Failed, Saved }
public sealed record Reply<T>(Status Status, T Current);
