using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class IlModule
{
    private sealed partial class HeapReader
    {
        // Each accepted fragment has a stack contract. The getter consumes
        // this, reads one class reference (directly or through its address),
        // optionally wraps it by value and returns. No further entry IL runs.
        internal HeapCallSummary Compose(HeapCallSite site, AnalysisBudget budget)
        {
            string target = site.Target!;
            var evidence = site.Dependencies.ToHashSet();
            var method = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(site.ImplementationToken!.Value));
            var body = PrefixBody(method);
            var il = body.GetILReader();
            Expect(ref il, ILOpCode.Ldarg_0);
            bool guarded = Peek(il) == ILOpCode.Ldarg_0;
            if (guarded) il.ReadByte();
            int offset = il.Offset;
            Expect(ref il, guarded ? ILOpCode.Ldflda : ILOpCode.Ldfld);
            var handle = Operand(ref il, HandleKind.FieldDefinition);
            var definition = md.GetFieldDefinition((FieldDefinitionHandle)handle);
            if (definition.GetDeclaringType() != method.GetDeclaringType() ||
                guarded && definition.Attributes.HasFlag(FieldAttributes.InitOnly))
                throw new Unsupported("Expected a receiver field with a usable address");
            var field = Field(handle, target, HeapOp.Field);
            var signature = md.GetBlobReader(definition.Signature);
            signature.ReadSignatureHeader();
            var reference = ReferenceType(ref signature);
            var source = new HeapField(Class(method.GetDeclaringType(), target), md.GetString(definition.Name));
            var path = new HeapPath(0, [source]);
            string readMethod = target;
            if (guarded)
            {
                // The second parameter cannot influence the verified hit path.
                var op = (ILOpCode)il.ReadByte();
                if (op == ILOpCode.Ldc_i4_s) il.ReadSByte();
                else if (op == ILOpCode.Ldc_i4) il.ReadInt32();
                else if (op is < ILOpCode.Ldc_i4_m1 or > ILOpCode.Ldc_i4_8)
                    throw new Unsupported("Expected an integer argument");
                Expect(ref il, ILOpCode.Call);
                readMethod = GuardedRead(MetadataTokens.EntityHandle(il.ReadInt32()), reference,
                    site.ReceiverType!, evidence);
                offset = 1; // ldind.ref in the helper, not ldflda in the getter.
            }

            HeapField? result = null;
            if (Peek(il) == ILOpCode.Newobj)
            {
                il.ReadByte();
                var constructor = Operand(ref il, HandleKind.MemberReference);
                result = Wrapper((MemberReferenceHandle)constructor, method, reference, site.ResultType!, evidence);
            }
            else if (site.ResultType != field.Type)
                throw new Unsupported("Expected the reference itself as the result");
            Expect(ref il, ILOpCode.Ret);
            if (il.RemainingBytes != 0) throw new Unsupported("Trailing getter instructions");

            var schema = Schema().ToDictionary(t => t.Name);
            var compatible = ImmutableHashSet.CreateBuilder<string>();
            foreach (var type in schema.Values)
            {
                budget.Charge();
                if (!type.Abstract && Derives(schema, type.Name, field.Type!)) compatible.Add(type.Name);
                if (type.ImportedVersion != null)
                    evidence.Add(new(type.Name, type.ImportedVersion, EvidenceKind.ImplementationType));
            }
            budget.Charge(evidence.Count);
            return new(site, new(path, readMethod, $"{readMethod} IL_{offset:x4}"), result,
                guarded, compatible.ToImmutable(), [.. evidence], budget.Work);
        }

        private bool Derives(Dictionary<string, HeapClass> schema, string type, string expected)
        {
            while (schema.TryGetValue(type, out var current))
            {
                charge?.Invoke(1);
                if (type == expected) return true;
                if (current.Parent == null) return false;
                type = current.Parent;
            }
            return false;
        }

        private MethodBodyBlock PrefixBody(MethodDefinition method)
        {
            var body = pe.GetMethodBody(method.RelativeVirtualAddress);
            if (!body.ExceptionRegions.IsEmpty) throw new Unsupported("Exception regions in call prefix");
            charge?.Invoke(1 + body.Size / 16);
            return body;
        }

        private static ILOpCode Peek(BlobReader il) => (ILOpCode)il.ReadByte();

        private static void Expect(ref BlobReader il, ILOpCode expected)
        {
            if ((ILOpCode)il.ReadByte() != expected)
                throw new Unsupported($"Expected {expected} in call prefix");
        }

        private static EntityHandle Operand(ref BlobReader il, HandleKind kind)
        {
            var handle = MetadataTokens.EntityHandle(il.ReadInt32());
            if (handle.IsNil || handle.Kind != kind) throw new Unsupported($"Expected {kind} in call prefix");
            return handle;
        }

        private static EntityHandle ReferenceType(ref BlobReader signature)
        {
            if (signature.ReadByte() != (byte)SignatureTypeKind.Class)
                throw new Unsupported("Expected a class reference in call prefix");
            return signature.ReadTypeHandle();
        }

        // Resolve the field's class to a definition once. Every occurrence in
        // the caller and the callee must name that class in its own token space.
        private (HeapReader Owner, TypeDefinitionHandle Type) Definition(EntityHandle handle)
        {
            if (handle.Kind == HandleKind.TypeDefinition) return (this, (TypeDefinitionHandle)handle);
            if (handle.Kind == HandleKind.TypeReference && imports != null)
                return (imports, imports.ResolveReference(md, (TypeReferenceHandle)handle, "call prefix"));
            throw new Unsupported("Missing class or value type implementation");
        }

        private string GuardedRead(EntityHandle call, EntityHandle reference, string receiver,
            HashSet<Dependency> evidence)
        {
            var (reader, type) = Definition(reference);
            MethodDefinitionHandle handle;
            if (call.Kind == HandleKind.MethodDefinition && reader == this && !call.IsNil)
                handle = (MethodDefinitionHandle)call;
            else if (call.Kind == HandleKind.MemberReference && reader != this && !call.IsNil)
            {
                var member = md.GetMemberReference((MemberReferenceHandle)call);
                if (member.Parent != reference || !MatchesCall(md.GetBlobReader(member.Signature), reference, false))
                    throw new Unsupported("Expected a byref reader on the field class");
                handle = reader.UniqueCall(type, md.GetString(member.Name), type, false);
            }
            else throw new Unsupported("Unsupported byref call operand");
            string name = reader.Class(type, "byref reader");
            if (!Derives(Schema().ToDictionary(t => t.Name), receiver, name))
                throw new Unsupported("Incompatible helper receiver");
            return reader.ReadHit(handle, type, md, name, evidence);
        }

        private string ReadHit(MethodDefinitionHandle handle, TypeDefinitionHandle type, MetadataReader caller,
            string name, HashSet<Dependency> evidence)
        {
            var helper = md.GetMethodDefinition(handle);
            if (helper.GetDeclaringType() != type || helper.Attributes.HasFlag(MethodAttributes.SpecialName) ||
                !MatchesCall(md.GetBlobReader(helper.Signature), type, false))
                throw new Unsupported("Unexpected byref helper signature");
            CheckCallable(helper, caller);
            var body = PrefixBody(helper);
            if (body.LocalSignature.IsNil) throw new Unsupported("Expected a saved reference");
            var locals = md.GetBlobReader(md.GetStandaloneSignature(body.LocalSignature).Signature);
            if (locals.ReadByte() != 7 || locals.ReadCompressedInteger() < 1 || ReferenceType(ref locals) != type)
                throw new Unsupported("Expected a class reference in local zero");
            var il = body.GetILReader();
            Expect(ref il, ILOpCode.Ldarg_1);
            Expect(ref il, ILOpCode.Ldind_ref);
            Expect(ref il, ILOpCode.Stloc_0);
            Expect(ref il, ILOpCode.Ldloc_0);
            int delta = (ILOpCode)il.ReadByte() switch
            {
                ILOpCode.Brtrue_s => il.ReadSByte(),
                ILOpCode.Brtrue => il.ReadInt32(),
                _ => throw new Unsupported("Expected a branch on the saved reference")
            };
            if (delta <= 0 || delta != il.RemainingBytes - 2)
                throw new Unsupported("Expected a forward branch to the final return");
            il.Offset += delta;
            Expect(ref il, ILOpCode.Ldloc_0);
            Expect(ref il, ILOpCode.Ret);
            string key = HeapKey.Format(name + "." + md.GetString(helper.Name), [name, "ref " + name, "int"], true);
            evidence.Add(new(key, imageOwner.Version, EvidenceKind.IL));
            return key;
        }

        private void CheckCallable(MethodDefinition method, MetadataReader caller)
        {
            var access = method.Attributes & MethodAttributes.MemberAccessMask;
            if (access != MethodAttributes.Public && !(access == MethodAttributes.Assembly &&
                    (caller == md || IsFriend(caller))) ||
                (method.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual |
                    MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) != 0 ||
                method.GetGenericParameters().Count != 0 || method.RelativeVirtualAddress == 0 ||
                method.ImplAttributes != MethodImplAttributes.IL ||
                HasAttribute(md, method.GetCustomAttributes(), "UnmanagedCallersOnlyAttribute"))
                throw new Unsupported("Inaccessible or unsupported prefix implementation");
        }

        private MethodDefinitionHandle UniqueCall(TypeDefinitionHandle owner, string name, EntityHandle reference, bool ctor)
        {
            MethodDefinitionHandle match = default;
            foreach (var handle in md.GetTypeDefinition(owner).GetMethods())
            {
                charge?.Invoke(1);
                var method = md.GetMethodDefinition(handle);
                if (!md.StringComparer.Equals(method.Name, name) ||
                    !MatchesCall(md.GetBlobReader(method.Signature), reference, ctor)) continue;
                if (!match.IsNil) throw new Unsupported("Ambiguous prefix member");
                match = handle;
            }
            if (match.IsNil) throw new Unsupported("Missing prefix member " + name);
            return match;
        }

        // void .ctor(C) or C Read(ref C, int), both non-generic instances.
        private static bool MatchesCall(BlobReader signature, EntityHandle reference, bool ctor)
        {
            if (signature.ReadByte() != 0x20 || signature.ReadCompressedInteger() != (ctor ? 1 : 2)) return false;
            if (ctor)
            {
                if (signature.ReadByte() != (byte)SignatureTypeCode.Void) return false;
            }
            else if (signature.ReadByte() != (byte)SignatureTypeKind.Class ||
                signature.ReadTypeHandle() != reference || signature.ReadByte() != (byte)SignatureTypeCode.ByReference)
                return false;
            return signature.ReadByte() == (byte)SignatureTypeKind.Class && signature.ReadTypeHandle() == reference &&
                (ctor || signature.ReadByte() == (byte)SignatureTypeCode.Int32) && signature.RemainingBytes == 0;
        }

        private HeapField Wrapper(MemberReferenceHandle handle, MethodDefinition getter, EntityHandle reference,
            string result, HashSet<Dependency> evidence)
        {
            var member = md.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeSpecification || !md.StringComparer.Equals(member.Name, ".ctor") ||
                !MatchesCall(md.GetBlobReader(member.Signature), reference, true))
                throw new Unsupported("Expected a single-reference value constructor");
            var spec = md.GetTypeSpecification((TypeSpecificationHandle)member.Parent);
            // Dispatch already checked this exact closed result and its constraints.
            var signature = md.GetBlobContent(getter.Signature);
            var blob = md.GetBlobReader(spec.Signature);
            if (!signature.AsSpan(2..).SequenceEqual(md.GetBlobContent(spec.Signature).AsSpan()) ||
                blob.ReadByte() != (byte)SignatureTypeCode.GenericTypeInstance ||
                blob.ReadByte() != (byte)SignatureTypeKind.ValueType)
                throw new Unsupported("Expected a constructor of the exact result type");
            var (reader, wrapper) = Definition(blob.ReadTypeHandle());
            var (owner, value) = Definition(reference);
            if (reader != owner) throw new Unsupported("Expected the value and field classes in one image");
            return reader.CopiedField(wrapper, value, md, result, evidence);
        }

        // The fresh value's only instance cell receives the incoming reference.
        // The open parent in the constructor must be this very definition at !0.
        private HeapField CopiedField(TypeDefinitionHandle wrapper, TypeDefinitionHandle value, MetadataReader caller,
            string result, HashSet<Dependency> evidence)
        {
            var ctor = md.GetMethodDefinition(UniqueCall(wrapper, ".ctor", value, true));
            CheckCallable(ctor, caller);
            if (!ctor.Attributes.HasFlag(MethodAttributes.SpecialName | MethodAttributes.RTSpecialName))
                throw new Unsupported("Missing constructor flags");
            var il = PrefixBody(ctor).GetILReader();
            Expect(ref il, ILOpCode.Ldarg_0);
            Expect(ref il, ILOpCode.Ldarg_1);
            Expect(ref il, ILOpCode.Stfld);
            var operand = Operand(ref il, HandleKind.MemberReference);
            Expect(ref il, ILOpCode.Ret);
            if (il.RemainingBytes != 0) throw new Unsupported("Trailing constructor instructions");
            var member = md.GetMemberReference((MemberReferenceHandle)operand);
            if (member.Parent.Kind != HandleKind.TypeSpecification)
                throw new Unsupported("Expected a field on the open value type");
            var parent = md.GetTypeSpecification((TypeSpecificationHandle)member.Parent);
            var blob = md.GetBlobReader(parent.Signature);
            if (blob.ReadByte() != (byte)SignatureTypeCode.GenericTypeInstance ||
                blob.ReadByte() != (byte)SignatureTypeKind.ValueType || blob.ReadTypeHandle() != wrapper ||
                blob.ReadCompressedInteger() != 1 || blob.ReadByte() != (byte)SignatureTypeCode.GenericTypeParameter ||
                blob.ReadCompressedInteger() != 0 || blob.RemainingBytes != 0)
                throw new Unsupported("Unexpected declaring type for value field");

            string name = md.GetString(member.Name);
            var signature = md.GetBlobReader(member.Signature);
            if (name.Contains('.') || signature.ReadByte() != 6 || ReferenceType(ref signature) != value ||
                signature.RemainingBytes != 0)
                throw new Unsupported("Unexpected field reference");
            bool seen = false;
            foreach (var handle in md.GetTypeDefinition(wrapper).GetFields())
            {
                charge?.Invoke(1);
                var field = md.GetFieldDefinition(handle);
                if (field.Attributes.HasFlag(FieldAttributes.Static)) continue;
                if (seen || !md.StringComparer.Equals(field.Name, name) ||
                    !md.GetBlobContent(field.Signature).AsSpan().SequenceEqual(md.GetBlobContent(member.Signature).AsSpan()))
                    throw new Unsupported("Expected a single matching reference field");
                seen = true;
            }
            if (!seen) throw new Unsupported("Missing value field");
            evidence.Add(new($"{result}..ctor({Class(value, result)})", imageOwner.Version, EvidenceKind.IL));
            return new(result, name);
        }
    }
}
