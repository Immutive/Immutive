using BusinessDataManagement;
using System.Globalization;

namespace P4a;
internal static class Program
{
    public static async Task Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        await ConfigurationEditor.SettingsChecks.Run();
        await Checks.Run();
        using var db = new TestFile();
        var store = new Store(db.Path);
        Contracts.Run(store);
        if (args is ["--bench", var folder]) Bench.Run(store.Catalog, folder);
    }
}
