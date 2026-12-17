using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;

// Compare the declared CLI signature, not the display name or the concrete type arguments of a call.
// 表示名や呼び出し側の具体的な型引数ではなく、宣言された CLI 署名で照合する。
internal sealed class Signatures : ISignatureTypeProvider<string, object?>
{
    public const string Library = "Immutive.StructuralView";
    private const string Prefix = "[" + Library + "]";

    public Dictionary<string, string?> Catalog(MetadataReader reader)
    {
        if (reader.GetString(reader.GetAssemblyDefinition().Name) != Library)
            throw new InvalidDataException("Unexpected runtime assembly.");

        var result = new Dictionary<string, string?>();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            bool visible = Visible(type);
            var name = GetTypeFromDefinition(reader, handle, 0);
            foreach (var member in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(member);
                var id = reader.GetString(method.Name);
                var signature = Format(name, id, method.DecodeSignature(this, null));
                var kind = id switch
                {
                    ".ctor" => "constructor",
                    _ when id.StartsWith("get_", StringComparison.Ordinal) => "getter",
                    _ when id.StartsWith("set_", StringComparison.Ordinal) => "setter",
                    _ when id.StartsWith("op_", StringComparison.Ordinal) => "operator",
                    _ => "method"
                };
                result.Add(signature, visible && (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public
                    ? kind : null);
            }
        }
        return result;

        bool Visible(TypeDefinition type) => (type.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public => true,
            TypeAttributes.NestedPublic => Visible(reader.GetTypeDefinition(type.GetDeclaringType())),
            _ => false
        };
    }

    public string? Reference(MetadataReader reader, MemberReference member)
    {
        if (member.GetKind() != MemberReferenceKind.Method) return null;
        var parent = member.Parent;
        // An array of Box<T> owns its own constructor, Get and Set, independently of Box<T>.
        // Box<T> の矩形配列のコンストラクタ、Get、Set は配列自身のメンバー。
        if (parent.Kind == HandleKind.TypeSpecification)
        {
            var spec = reader.GetTypeSpecification((TypeSpecificationHandle)parent);
            if (reader.GetBlobReader(spec.Signature).ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
                return null;
        }
        var name = parent.Kind switch
        {
            HandleKind.TypeReference => GetTypeFromReference(reader, (TypeReferenceHandle)parent, 0),
            HandleKind.TypeSpecification => GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)parent, 0),
            _ => ""
        };
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        // MemberRef already uses !n/!!n in the signature. Remove only the constructed receiver's arguments.
        // 署名中の !n と !!n は残し、呼び出し先の型に指定した具体的な型引数だけを除く。
        int start = name.IndexOf('<');
        if (start >= 0) name = name[..start];
        return Format(name, reader.GetString(member.Name), member.DecodeMethodSignature(this, null));
    }

    private static string Format(string owner, string method, MethodSignature<string> signature)
    {
        string arity = signature.GenericParameterCount == 0 ? "" : "``" + signature.GenericParameterCount;
        return $"{owner}::{method}{arity}({string.Join(", ", signature.ParameterTypes)}) -> {signature.ReturnType}";
    }

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte kind)
    {
        var type = reader.GetTypeDefinition(handle);
        string name = type.IsNested
            ? GetTypeFromDefinition(reader, type.GetDeclaringType(), kind) + "+"
            : "[" + reader.GetString(reader.GetAssemblyDefinition().Name) + "]" + reader.GetString(type.Namespace) + ".";
        return name + reader.GetString(type.Name);
    }

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte kind)
    {
        var type = reader.GetTypeReference(handle);
        var scope = type.ResolutionScope;
        var prefix = scope.Kind switch
        {
            HandleKind.TypeReference => GetTypeFromReference(reader, (TypeReferenceHandle)scope, kind) + "+",
            HandleKind.AssemblyReference => "[" + reader.GetString(reader.GetAssemblyReference(
                (AssemblyReferenceHandle)scope).Name) + "]" + reader.GetString(type.Namespace) + ".",
            _ => reader.GetString(type.Namespace) + "."
        };
        return prefix + reader.GetString(type.Name);
    }

    public string GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte kind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, context);
    public string GetPrimitiveType(PrimitiveTypeCode type) => type.ToString();
    public string GetSZArrayType(string item) => item + "[]";
    public string GetArrayType(string item, ArrayShape shape) => item + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetGenericInstantiation(string type, ImmutableArray<string> args) => $"{type}<{string.Join(", ", args)}>";
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetByReferenceType(string type) => type + "&";
    public string GetPointerType(string type) => type + "*";
    public string GetPinnedType(string type) => type + " pinned";
    public string GetFunctionPointerType(MethodSignature<string> signature) => Format("", "fnptr", signature);
    public string GetModifiedType(string modifier, string type, bool required) =>
        $"{type} {(required ? "modreq" : "modopt")}({modifier})";
}
