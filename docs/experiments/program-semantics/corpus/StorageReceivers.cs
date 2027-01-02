using System.Reflection;
using System.Reflection.Metadata;

// One concrete object proves nonemptiness of a direct entry. Never use this
// index to resolve a virtual call or to claim that the hierarchy is closed.
internal static class StorageReceivers
{
    private static bool Ordinary(TypeDefinition t) =>
        (t.Attributes & (TypeAttributes.Interface | TypeAttributes.Import | TypeAttributes.ExplicitLayout)) == 0 &&
        t.GetGenericParameters().Count == 0;

    // In metadata order retain one concrete descendant for each abstract
    // ancestor. TypeSpec, TypeRef and any unresolved chain stop the search.
    internal static Dictionary<TypeDefinitionHandle, TypeDefinitionHandle> Index(MetadataReader md)
    {
        var choices = new Dictionary<TypeDefinitionHandle, TypeDefinitionHandle>();
        foreach (var leaf in md.TypeDefinitions)
        {
            var t = md.GetTypeDefinition(leaf);
            if (!Ordinary(t) || t.Attributes.HasFlag(TypeAttributes.Abstract) ||
                StorageEntries.Receiver(md, t) != "object") continue;
            var parent = t.BaseType;
            // Receiver has already checked this chain through to System.Object.
            while (parent.Kind == HandleKind.TypeDefinition && !parent.IsNil)
            {
                var h = (TypeDefinitionHandle)parent;
                var candidate = md.GetTypeDefinition(h);
                if (!Ordinary(candidate)) break;
                if (candidate.Attributes.HasFlag(TypeAttributes.Abstract) && !choices.TryAdd(h, leaf))
                    break; // The earlier path has the same suffix.
                parent = candidate.BaseType;
            }
        }
        return choices;
    }

    // Replay the TypeDef path of the proposed witness against the declaration.
    // A name match, interface implementation or overriding method is insufficient.
    internal static bool Reaches(MetadataReader md, TypeDefinitionHandle concrete, TypeDefinitionHandle declaration)
    {
        var current = md.GetTypeDefinition(concrete);
        if (!Ordinary(current) || current.Attributes.HasFlag(TypeAttributes.Abstract) ||
            StorageEntries.Receiver(md, current) != "object") return false;
        while (current.BaseType.Kind == HandleKind.TypeDefinition && !current.BaseType.IsNil)
        {
            var h = (TypeDefinitionHandle)current.BaseType;
            current = md.GetTypeDefinition(h);
            if (!Ordinary(current)) return false;
            if (h == declaration) return current.Attributes.HasFlag(TypeAttributes.Abstract);
        }
        return false;
    }
}
