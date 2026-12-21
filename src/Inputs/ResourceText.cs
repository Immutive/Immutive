using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;

namespace Immutive;

// Linked into the two independent packages. Avoid keeping collectible resource assemblies alive.
internal static class ResourceText
{
    private static readonly ConditionalWeakTable<Type, ResourceManager> Managers = new();

    internal static string? Read(Type resourceType, string key, CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        var manager = Managers.GetValue(resourceType, static type => new ResourceManager(type));
        try { return manager.GetString(key, language); }
        catch (MissingManifestResourceException) { return null; }
        catch (MissingSatelliteAssemblyException) { return null; }
    }
}
