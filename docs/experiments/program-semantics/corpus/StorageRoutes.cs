using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Structural upper bounds only. No target loading, binding or execution.
// Reflect over the SDK constants and consult the pinned images as PE data.
internal static partial class StorageRoutes
{
    private static readonly Dictionary<int, OpCode> Codes = typeof(OpCodes)
        .GetFields(BindingFlags.Static | BindingFlags.Public)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => (int)(ushort)o.Value);

    // Match the scope being tested, including conservative address and copy sites.
    // 1 = possible read, 2 = possible write. Neither implies a successful event.
    private static int Mask(string op) => op switch
    {
        "box" or "cpobj" or "cpblk" or "constrained." => 3,
        "ldfld" or "ldsfld" or "ldflda" or "ldsflda" or "ldlen" or "ldobj" or
            "unbox" or "unbox.any" or "ldelem" or "ldelema" => 1,
        "stfld" or "stsfld" or "initobj" or "initblk" or "stobj" or "stelem" => 2,
        _ when op.StartsWith("ldind.", StringComparison.Ordinal) ||
            op.StartsWith("ldelem.", StringComparison.Ordinal) => 1,
        _ when op.StartsWith("stind.", StringComparison.Ordinal) ||
            op.StartsWith("stelem.", StringComparison.Ordinal) => 2,
        _ => 0
    };

    private sealed record Node(string Op, int Access, bool Branch, bool Constrained, int[] Next);

    private static Dictionary<int, Node> Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var il = new BinaryReader(stream);
        var graph = new Dictionary<int, Node>();
        bool constrained = false;
        while (stream.Position < bytes.Length)
        {
            int offset = (int)stream.Position;
            int first = il.ReadByte();
            var code = Codes[first == 0xfe ? 0xfe00 | il.ReadByte() : first];
            var op = code.Name ?? throw new InvalidDataException("Unnamed instruction");
            var next = new List<int>();
            switch (code.OperandType)
            {
                case OperandType.ShortInlineBrTarget:
                    next.Add(il.ReadSByte() + (int)stream.Position);
                    break;
                case OperandType.InlineBrTarget:
                    next.Add(checked(il.ReadInt32() + (int)stream.Position));
                    break;
                case OperandType.InlineSwitch:
                    int n = il.ReadInt32();
                    if (n < 0 || n > (bytes.Length - (int)stream.Position) / 4) throw new InvalidDataException("Bad switch size");
                    int end = (int)stream.Position + n * 4;
                    for (int i = 0; i < n; i++) next.Add(checked(end + il.ReadInt32()));
                    break;
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar: il.ReadByte(); break;
                case OperandType.InlineVar: il.ReadUInt16(); break;
                case OperandType.InlineI8 or OperandType.InlineR: il.ReadInt64(); break;
                case OperandType.InlineField or OperandType.InlineI or OperandType.InlineMethod or
                    OperandType.InlineSig or OperandType.InlineString or OperandType.InlineTok or
                    OperandType.InlineType or OperandType.ShortInlineR: il.ReadInt32(); break;
                default: throw new InvalidDataException(code.OperandType.ToString());
            }
            if (op != "jmp" && code.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
                next.Add((int)stream.Position);
            graph.Add(offset, new(op, Mask(op), code.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch,
                constrained, next.ToArray()));
            if (op == "constrained.") constrained = true;
            else if (code.OpCodeType != OpCodeType.Prefix) constrained = false;
        }
        if (!graph.ContainsKey(0) || graph.Values.SelectMany(v => v.Next).Any(x => !graph.ContainsKey(x)))
            throw new InvalidDataException("Expected all successors to be instruction boundaries");
        return graph;
    }

    private enum Mode { Linear, Local, Direct, Across }

    private static HashSet<int> Reach(Dictionary<int, Node> graph, Mode mode, HashSet<int>? allowed = null)
    {
        var seen = new HashSet<int>();
        var work = new Stack<int>();
        work.Push(0);
        while (work.TryPop(out int pc))
        {
            if (!seen.Add(pc)) continue;
            var node = graph[pc];
            if (mode != Mode.Across && Transfer(node) && !(mode == Mode.Direct && allowed!.Contains(pc)))
                continue;
            if (mode == Mode.Linear && node.Branch) continue;
            foreach (int target in node.Next) work.Push(target);
        }
        return seen;
    }

    // Decoder fixtures only. Bytes need no runtime, PE or valid stack.
    private static void CheckRoutes()
    {
        // At offset 0, switch targets 16 and 14, default at 13.
        // Removing the first or default edge loses one access.
        Check([0x45, 2, 0, 0, 0, 3, 0, 0, 0, 1, 0, 0, 0, 0x54, 0x2a, 0x00, 0x4a, 0x2a],
            [], [13, 16], [13, 16], 3);
        // Long forward jump to a conditional short back edge at 7.
        Check([0x38, 2, 0, 0, 0, 0x4a, 0x2a, 0x2d, 0xfc, 0x54, 0x2a],
            [], [5, 9], [5, 9], 3);
        // An infinite back edge excludes the lexical store.
        Check([0x4a, 0x38, 0xfa, 0xff, 0xff, 0xff, 0x54, 0x2a], [0], [0], [0], 1);
        foreach (byte op in new byte[] { 0x28, 0x29, 0x6f, 0x73 })
            Check([0x4a, op, 1, 0, 0, 6, 0x54, 0x2a], [0], [0], [0, 6], 3);
        Check([0x27, 1, 0, 0, 6, 0x54, 0x2a], [], [], [], 0);
        Check([0x70, 1, 0, 0, 1, 0x2a], [0], [0], [0], 3);
        Check([0xfe, 0x17, 0x2a], [0], [0], [0], 3);

        static void Check(byte[] bytes, int[] straight, int[] local, int[] across, int expected)
        {
            var graph = Read(bytes);
            int[] Sites(Mode mode) => Reach(graph, mode).Where(i => graph[i].Access != 0).Order().ToArray();
            if (!Sites(Mode.Linear).SequenceEqual(straight) || !Sites(Mode.Local).SequenceEqual(local) ||
                !Sites(Mode.Across).SequenceEqual(across) ||
                across.Aggregate(0, (s, i) => s | graph[i].Access) != expected)
                throw new InvalidDataException("Route fixture failed: " + Convert.ToHexString(bytes));
        }
    }

    internal static void Report(IEnumerable<(string Group, string Name, byte[] Bytes)> images, bool returns = false)
    {
        CheckRoutes();
        if (returns) CheckReturns();
        Console.WriteLine(returns ? "group\timage\ttoken\tdirect\tfirst" : "group\timage\ttoken\teh\tlinear\tlocal\tacross\tall\tsites");
        foreach (var (group, image, bytes) in images)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, image);
            foreach (int token in StorageDemandScope.Select(md))
            {
                var m = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
                var block = pe.GetMethodBody(m.RelativeVirtualAddress);
                var body = block.GetILBytes() ?? throw new InvalidDataException("No CIL");
                var g = Read(body);
                bool eh = !block.ExceptionRegions.IsEmpty;
                HashSet<int> Points(Mode mode) => eh ? [.. g.Keys] : Reach(g, mode);
                var linear = Points(Mode.Linear);
                var local = Points(Mode.Local);
                var across = Points(Mode.Across);
                if (!linear.IsSubsetOf(local) || !local.IsSubsetOf(across))
                    throw new InvalidDataException("Reachable sets not nested");
                int Score(IEnumerable<int> set) => set.Aggregate(0, (mask, offset) => mask | g[offset].Access);
                if (returns)
                {
                    string facts = eh ? "-\t-" : Returns(md, body, g, local, Score(across));
                    Console.WriteLine($"{group}\t{image}\t{token:X8}\t{facts}");
                    continue;
                }
                string sites = string.Join(",", linear.Where(i => g[i].Access != 0).Order().Select(i => $"{i}:{g[i].Access}"));
                Console.WriteLine($"{group}\t{image}\t{token:X8}\t{(eh ? 1 : 0)}\t{Score(linear)}\t{Score(local)}\t" +
                    $"{Score(across)}\t{Score(g.Keys)}\t{sites}");
            }
        }
    }
}
