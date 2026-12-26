using BusinessDataManagement;
using ConfigurationEditor;

namespace P4a;

internal static partial class SettingsUpdate
{
    [TypedUpdates.Generate]
    private static Settings? Build(Settings original, [TypedUpdates.Input] ConfigurationEditor.Draft Draft,
        out string? error) => Applications.Accept(Draft, out error);
}

internal static partial class OrderUpdate
{
    [TypedUpdates.Generate]
    private static Book? Build(Book original, [TypedUpdates.Input] Catalog Catalog,
        [TypedUpdates.Input] BusinessDataManagement.Draft Draft, out string? error) =>
        Applications.Replace(original, Catalog, Draft, out error);
}
