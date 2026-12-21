using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;

namespace Immutive;

// Linked into the two independent packages. Avoid keeping collectible resource assemblies alive.
internal sealed class ResourceText
{
    private static readonly ConditionalWeakTable<Type, ResourceText> Sources = new();
    // Keep display fallback out of the exact-language audit cache.
    private readonly ResourceManager manager;
    private readonly ResourceManager display;
    private readonly ConditionalWeakTable<CultureInfo, ResourceSet?> files = new();

    private ResourceText(Type type) => (manager, display) = (new(type), new(type));

    internal static ResourceText For(Type type) => Sources.GetValue(type, static t => new(t));

    // Never let GetString cache a parent file under its child's name. Cache misses too.
    // 親言語のファイルを子の名前で記憶しない。ファイルがない場合も再検索を避ける。
    internal ResourceSet? Exact(CultureInfo language) =>
        files.TryGetValue(language, out var set) ? set : files.GetValue(language, Load);

    private ResourceSet? Load(CultureInfo language)
    {
        try { return manager.GetResourceSet(language, createIfNotExists: true, tryParents: false); }
        catch (MissingManifestResourceException) { return null; }
        catch (MissingSatelliteAssemblyException) { return null; }
    }

    internal static string? GetString(ResourceSet? translations, string key)
    {
        try { return translations?.GetString(key); }
        catch (InvalidOperationException) { return null; } // Non-string resource
    }

    internal static string? Read(Type resourceType, string key, CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        try { return For(resourceType).display.GetString(key, language); }
        catch (MissingManifestResourceException) { return null; }
        catch (MissingSatelliteAssemblyException) { return null; }
        catch (InvalidOperationException) { return null; } // Non-string resource
    }
}
