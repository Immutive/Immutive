using System.Reflection;
using System.Security.Cryptography;
using System.Text;

enum Verdict : byte { Total, External, Division, Unknown }
enum Mode { Full, Signature, Assembly, Method }

static class Check
{
    // Reference check for just the emitted static Int32 -> Int32 examples.
    public static Verdict Analyze(Snapshot image, MethodInfo method)
    {
        if (!method.IsStatic || method.ReturnType != typeof(int) || method.GetParameters() is not [var arg] ||
            arg.ParameterType != typeof(int) || method.DeclaringType!.TypeInitializer != null)
            return Verdict.Unknown;
        var il = method.GetMethodBody()!.GetILAsByteArray()!;
        return il switch
        {
            [>= 0x15 and <= 0x1e, 0x2a] or [0x1f, _, 0x2a] => Verdict.Total, // ldc.i4, ret
            [0x7e, _, _, _, _, 0x2a] => Verdict.External,                    // ldsfld
            [0x1f, _, 0x02, 0x5b, 0x2a] => Verdict.Division,                // constant / x
            [0x02, 0x28, _, _, _, _, 0x2a] when image.Target(method, il) is { } target =>
                Analyze(image, target),                                     // ldarg.0, call
            _ => Verdict.Unknown
        };
    }

    // The exact same call token can bind to a different method in a replacement image.
    // Retain resolved identities and initializer presence along the single possible edge.
    public static byte[]? MethodKey(Snapshot image, MethodInfo entry)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8);
        var method = entry;
        while (true)
        {
            writer.Write(method.Module.Assembly.FullName!);
            writer.Write(method.DeclaringType!.FullName!);
            writer.Write(method.ToString()!);
            writer.Write(method.DeclaringType.TypeInitializer != null);
            var il = method.GetMethodBody()!.GetILAsByteArray()!;
            writer.Write(il.Length);
            writer.Write(il);
            if (il is not [0x02, 0x28, _, _, _, _, 0x2a]) break;
            if (image.Target(method, il) is not { } target) return null;
            method = target;
        }
        return SHA256.HashData(buffer.ToArray());
    }

    // Assembly mode uses the complete two-DLL input set, even for a constant method.
    public static byte[]? AssemblyKey(Snapshot image) => image.Rates is null ? null :
        SHA256.HashData([.. SHA256.HashData(image.Pricing), .. SHA256.HashData(image.Rates)]);
}

// Entries are indexed in the fixed order checked by Program. Each baseline is total.
// A changed proof also invalidates any previous computed value.
sealed class Cache
{
    readonly Mode mode;
    readonly byte[] evidence;
    public int Bytes => evidence.Length;

    public Cache(Mode mode, Snapshot previous)
    {
        this.mode = mode;
        if (mode == Mode.Full) { evidence = []; return; }
        using var data = new MemoryStream();
        foreach (var entry in previous.Roots)
        {
            var verdict = Check.Analyze(previous, entry);
            if (verdict != Verdict.Total) throw new Exception("Only verified baselines can be reused");
            data.WriteByte((byte)verdict);
        }
        if (mode == Mode.Assembly)
            data.Write(Check.AssemblyKey(previous) ?? throw new Exception("Missing input"));
        if (mode == Mode.Method)
            foreach (var root in previous.Roots)
                data.Write(Check.MethodKey(previous, root) ?? throw new Exception("Unresolved call"));
        evidence = data.ToArray();
    }

    public (Verdict[] Verdicts, int Mask) Evaluate(Snapshot next)
    {
        int n = next.Roots.Length;
        bool sameGroup = mode == Mode.Signature || mode == Mode.Assembly &&
            evidence.AsSpan(n).SequenceEqual(Check.AssemblyKey(next));
        var verdicts = new Verdict[n];
        var changed = 0;
        for (int i = 0; i < n; i++)
        {
            if (sameGroup || mode == Mode.Method && evidence.AsSpan(n + i * 32, 32)
                    .SequenceEqual(Check.MethodKey(next, next.Roots[i])))
                verdicts[i] = (Verdict)evidence[i];
            else
            {
                verdicts[i] = Check.Analyze(next, next.Roots[i]);
                changed |= 1 << i;
            }
        }
        return (verdicts, changed);
    }
}
