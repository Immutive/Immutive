namespace Supported;

public sealed record Example<S, I, E>(string Name, S Initial, I Input, S Expected, E Effect,
    (I Input, string Error)[] Rejected, Func<S, I, (S Next, E Effect, string? Error)> Decide)
    where S : struct where I : struct where E : struct;
