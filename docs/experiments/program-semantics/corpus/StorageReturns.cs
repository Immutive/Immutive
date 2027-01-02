using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Necessary conditions on the subject's own activation. A return is an edge,
// not a claim that the callee can return or that a particular input exists.
internal static partial class StorageRoutes
{
    private static bool Transfer(Node n) => n.Op is "call" or "calli" or "callvirt" or "newobj" or "jmp";

    private static string Kind(MetadataReader md, Node n, int token)
    {
        if (n.Constrained) return "prefix";
        if (n.Op is "calli" or "jmp") return "indirect";
        var h = MetadataTokens.EntityHandle(token);
        if (h.Kind == HandleKind.MemberReference) return "member";
        if (h.Kind == HandleKind.MethodSpecification) return "spec";
        if (h.Kind != HandleKind.MethodDefinition || h.IsNil) throw new InvalidDataException("Not a method");
        var def = md.GetMethodDefinition((MethodDefinitionHandle)h);
        if (n.Op == "callvirt" && def.Attributes.HasFlag(MethodAttributes.Virtual)) return "slot";
        const MethodImplAttributes allowed = MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization |
            MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization;
        if (def.RelativeVirtualAddress == 0 || (def.ImplAttributes & ~allowed) != 0 ||
            (def.Attributes & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) != 0) return "runtime";
        return "direct";
    }

    // Least fixed point of the two-bit may lattice on the reverse graph.
    // After any change, propagate new bits to predecessors, including back edges.
    private static Dictionary<int, int> Later(Dictionary<int, Node> graph)
    {
        var back = graph.Keys.ToDictionary(i => i, _ => new List<int>());
        foreach (var (i, node) in graph)
            foreach (int successor in node.Next) back[successor].Add(i);
        var result = graph.ToDictionary(p => p.Key, p => p.Value.Access);
        var work = new Stack<int>(graph.Keys.Where(i => result[i] != 0));
        while (work.TryPop(out int i))
            foreach (int p in back[i])
            {
                int union = result[p] | result[i];
                if (result[p] == union) continue;
                result[p] = union;
                work.Push(p);
            }
        return result;
    }

    // Independent forward enumeration on the decoded graph, only for the study.
    // Tag the state with its first transfer. Re-entering the entry in a loop
    // does not forget the tag. A tail jump has no successor.
    private static Dictionary<int, int> Forward(Dictionary<int, Node> graph)
    {
        var seen = new HashSet<(int, int)>();
        var work = new Queue<(int, int)>();
        var events = new Dictionary<int, int>();
        work.Enqueue((0, -1));
        while (work.TryDequeue(out var pair))
        {
            if (!seen.Add(pair)) continue;
            var (i, tag) = pair;
            var node = graph[i];
            events[tag] = events.GetValueOrDefault(tag) | node.Access;
            if (tag == -1 && Transfer(node)) tag = i;
            foreach (int successor in node.Next) work.Enqueue((successor, tag));
        }
        return events;
    }

    private static Dictionary<int, int> First(Dictionary<int, Node> graph, HashSet<int> prefix)
    {
        var after = Later(graph);
        var verify = Forward(graph);
        int before = prefix.Aggregate(0, (s, i) => s | graph[i].Access);
        if (verify[-1] != before) throw new InvalidDataException("Local mask");
        var result = new Dictionary<int, int>();
        foreach (int i in prefix.Where(i => Transfer(graph[i])))
        {
            int mask = graph[i].Next.Aggregate(0, (s, pc) => s | after[pc]);
            if (mask != verify.GetValueOrDefault(i)) throw new InvalidDataException("Return edge");
            verify.Remove(i);
            // No return is required when the prefix may already contain that access.
            if ((mask & ~before) != 0) result[i] = mask & ~before;
        }
        if (verify.Count != 1 || !verify.ContainsKey(-1)) throw new InvalidDataException("Missing first transfer");
        return result;
    }

    private static string Returns(MetadataReader md, byte[] bytes, Dictionary<int, Node> graph,
        HashSet<int> prefix, int across)
    {
        var first = First(graph, prefix);
        var calls = new Dictionary<int, (string Kind, int Token)>();
        foreach (var (i, node) in graph.Where(p => Transfer(p.Value)))
        {
            // These five opcodes are one byte followed by a four-byte token.
            int token = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i + 1));
            calls[i] = (Kind(md, node, token), token);
        }
        int MaskOf(IEnumerable<int> set) => set.Aggregate(0, (s, i) => s | graph[i].Access);
        var direct = Reach(graph, Mode.Direct, calls.Where(p => p.Value.Kind == "direct").Select(p => p.Key).ToHashSet());
        if (!prefix.IsSubsetOf(direct) || (MaskOf(direct) & ~across) != 0 ||
            (MaskOf(prefix) | first.Values.Aggregate(0, (s, m) => s | m)) != across)
            throw new InvalidDataException("Invalid return coverage");
        var items = first.Keys.Order().Select(i => $"{i}:{graph[i].Op}:{calls[i].Kind}:{calls[i].Token:X8}:{first[i]}");
        return $"{MaskOf(direct)}\t{string.Join(",", items)}";
    }

    private static void CheckReturns()
    {
        // Two different first calls followed by a read or write at the join.
        Check([0x2d, 8, 0x28, 1, 0, 0, 6, 0x2b, 6, 0x00, 0x73, 2, 0, 0, 6, 0x4a, 0x54, 0x2a],
            (2, 3), (10, 3));
        // A first call with no subsequent operation cannot be an obligation.
        Check([0x2d, 6, 0x28, 1, 0, 0, 6, 0x2a, 0x6f, 2, 0, 0, 6, 0x54, 0x2a], (8, 2));
        // After returning, a back edge reaches the read. The earlier read on
        // this path would change the answer, so the entry jumps over it.
        Check([0x2b, 2, 0x4a, 0x2a, 0x28, 1, 0, 0, 6, 0x2b, 0xf7], (4, 1));
        Check([0x27, 1, 0, 0, 6, 0x54, 0x2a]);
        Check([0x4a, 0x28, 1, 0, 0, 6, 0x4a, 0x54, 0x2a], (1, 2));
        // Equal operands identify neither the position nor the later event.
        Check([0x2d, 7, 0x28, 1, 0, 0, 6, 0x4a, 0x2a, 0x28, 1, 0, 0, 6, 0x54, 0x2a],
            (2, 1), (9, 2));
        CheckKinds();

        static void Check(byte[] bytes, params (int Offset, int Mask)[] expected)
        {
            var g = Read(bytes);
            var actual = First(g, Reach(g, Mode.Local));
            if (actual.Count != expected.Length || expected.Any(e => actual.GetValueOrDefault(e.Offset) != e.Mask))
                throw new InvalidDataException("First-return fixture failed: " + Convert.ToHexString(bytes));
        }
    }

    private static void CheckKinds()
    {
        // Same opcode and later event. Changing either the slot or the
        // second transfer changes reachability with only direct calls open.
        byte[] image = StorageInputs.Emit("""
            class C
            {
                public int Field;
                public int Load() => 1;
                public virtual int Open() => 2;
                static int Fixed(C c) => c.Load() + c.Field;
                static int Virtual(C c) => c.Open() + c.Field;
                static int Next(C c) => System.Math.Abs(c.Load()) + c.Field;
                static int Other(int i, C c) => System.Math.Abs(i) + c.Field;
            }
            """, Microsoft.CodeAnalysis.OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var methods = md.MethodDefinitions.ToDictionary(h => md.GetString(md.GetMethodDefinition(h).Name));
        int load = MetadataTokens.GetToken(methods["Load"]);
        int open = MetadataTokens.GetToken(methods["Open"]);
        int abs = MetadataTokens.GetToken(md.MemberReferences.Single(h =>
            md.StringComparer.Equals(md.GetMemberReference(h).Name, "Abs")));
        Check("Fixed", $"1\t1:callvirt:direct:{load:X8}:1");
        Check("Virtual", $"0\t1:callvirt:slot:{open:X8}:1");
        Check("Next", $"0\t1:callvirt:direct:{load:X8}:1");
        Check("Other", $"0\t1:call:member:{abs:X8}:1");

        void Check(string name, string expected)
        {
            var method = md.GetMethodDefinition(methods[name]);
            var bytes = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!;
            var graph = Read(bytes);
            var found = Returns(md, bytes, graph, Reach(graph, Mode.Local), 1);
            if (found != expected) throw new InvalidDataException($"Check {name}: {found}");
        }
    }
}
