using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Descriptive strata only. The spelling of an attribute is not proof of
// provenance, and a type name is not an assembly binding.
internal static class StorageOrigins
{
    internal static void Report(IEnumerable<(string Group, string Name, byte[] Bytes)> images)
    {
        Console.WriteLine("group\timage\ttoken\towner\tattribute\tvalueBase");
        foreach (var (group, image, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, image);
            var owners = new Dictionary<TypeDefinitionHandle, (string Mark, string ValueBase)>();
            foreach (int token in StorageDemandScope.Select(md))
            {
                var m = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
                var owner = m.GetDeclaringType();
                if (!owners.TryGetValue(owner, out var info))
                {
                    var parent = owner;
                    string t = "absent";
                    for (int i = 0; !parent.IsNil; i++)
                    {
                        if (i >= md.TypeDefinitions.Count) throw new InvalidDataException("Cyclic declaring types");
                        var d = md.GetTypeDefinition(parent);
                        t = Combine(t, Mark(md, d.GetCustomAttributes()));
                        parent = d.GetDeclaringType();
                    }
                    owners[owner] = info = (t, ValueBase(md, md.GetTypeDefinition(owner).BaseType));
                }
                var mark = Combine(info.Mark, Mark(md, m.GetCustomAttributes()));
                Console.WriteLine($"{group}\t{image}\t{token:X8}\t{MetadataTokens.GetToken(owner):X8}\t{mark}\t{info.ValueBase}");
            }
        }
    }

    private static string Combine(string a, string b) => a == "present" || b == "present" ? "present" :
        a == "unknown" || b == "unknown" ? "unknown" : "absent";

    private static string Mark(MetadataReader md, CustomAttributeHandleCollection attributes)
    {
        string result = "absent";
        foreach (var a in attributes)
        {
            var ctor = md.GetCustomAttribute(a).Constructor;
            var owner = ctor.Kind == HandleKind.MethodDefinition
                ? md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType()
                : md.GetMemberReference((MemberReferenceHandle)ctor).Parent;
            StringHandle name, ns;
            if (owner.Kind == HandleKind.TypeReference)
            {
                var t = md.GetTypeReference((TypeReferenceHandle)owner);
                (name, ns) = (t.Name, t.Namespace);
            }
            else if (owner.Kind == HandleKind.TypeDefinition)
            {
                var t = md.GetTypeDefinition((TypeDefinitionHandle)owner);
                (name, ns) = (t.Name, t.Namespace);
            }
            else { result = "unknown"; continue; }
            if (md.StringComparer.Equals(name, "CompilerGeneratedAttribute") &&
                md.StringComparer.Equals(ns, "System.Runtime.CompilerServices")) return "present";
        }
        return result;
    }

    private static string ValueBase(MetadataReader md, EntityHandle h)
    {
        if (h.Kind != HandleKind.TypeReference) return "-";
        var t = md.GetTypeReference((TypeReferenceHandle)h);
        if (!md.StringComparer.Equals(t.Name, "ValueType") || !md.StringComparer.Equals(t.Namespace, "System") ||
            t.ResolutionScope.Kind != HandleKind.AssemblyReference) return "-";
        var a = md.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope);
        return $"{md.GetString(a.Name)}/{a.Version}/{(int)a.Flags}/{md.GetString(a.Culture)}/" +
            Convert.ToHexStringLower(md.GetBlobBytes(a.PublicKeyOrToken));
    }
}
