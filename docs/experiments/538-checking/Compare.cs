using Immutive.StateMachines;
using static Immutive.StateMachines.Decision<Phase>;

// Independent business expectations. A second approval is refused until an
// edit invalidates the first one. Published is fixed as terminal in every design.
// Columns: Approve, Edit, Publish. Null means refusal. Draft + Edit is accepted
// even though the phase is unchanged.
Phase?[] expected = [
    Phase.Approved, Phase.Draft, null,             // Draft
    null,           Phase.Draft, Phase.Published   // Approved
];

int before = 0, after = 0, reference = 0;
const int designs = 4 * 4 * 4 * 4 * 4 * 4;
for (int design = 0; design < designs; design++)
{
    // Two bits per cell: any of the three target states, or refusal.
    Phase?[] table = new Phase?[6];
    for (int i = 0; i < table.Length; i++)
    {
        int value = (design >> (2 * i)) & 3;
        table[i] = value == 3 ? null : (Phase)value;
    }

    Decision<Phase> Decide(Phase phase, Command input) =>
        phase != Phase.Published && table[3 * (int)phase + (int)input] is Phase target
            ? Accept(target) : Reject("Unavailable");

    bool original = Before.Passes(Decide);
    bool revised = After.Passes(Decide);
    bool correct = table.SequenceEqual(expected);
    if (original) before++;
    if (revised) after++;
    if (correct) reference++;
    if (original || revised || correct)
    {
        var differences = Enumerable.Range(0, table.Length).Where(i => table[i] != expected[i])
            .Select(i => $"{(Phase)(i / 3)} + {(Command)(i % 3)} -> {table[i]?.ToString() ?? "Reject"}");
        Console.WriteLine($"#{design} before={original} after={revised} " +
            (correct ? "matches reference" : string.Join(", ", differences)));
    }
    if (revised != correct || (correct && !original))
        throw new InvalidOperationException($"Unexpected verdict for design #{design}");
}
Console.WriteLine($"{designs} designs, before={before}, after={after}, reference={reference}");
if ((before, after, reference) != (6, 1, 1))
    throw new InvalidOperationException("Unexpected survivor counts.");
