using Immutive.StructuralView.Editing;

namespace ConfigurationEditor;

// Keep each application's generated JSON context and internal analyzer markers private.
public static class SettingsChecks
{
    public static Task Run() => Checks.Run();
    public static IEnumerable<EditProblem> Validate(DraftStructureEditing.Fields0 fields) =>
        DraftRules.Validate(fields, false);
    public static Settings? RoundTrip(Draft draft) =>
        Documents.Import(Documents.Serialize(draft.Pool, draft.Queues));
}
