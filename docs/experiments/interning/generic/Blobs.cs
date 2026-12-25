using Selective;
using static GenericProbe.Checks;

namespace GenericProbe;

// Second #75 control. Every stored asset must own its bytes. Only the
// alternate / pre-construction paths may skip the copy on a hit.
internal sealed class Blobs
{
    private static readonly Header Tag = new(1, "file", 1, 0m);
    private static readonly IEqualityComparer<Asset> ExactBytes = EqualityComparer<Asset>.Create(
        (a,b) => ReferenceEquals(a,b) || (a != null && b != null && a.SameValue(b)), Sample);
    private readonly Store? store;
    private readonly InterningContext? generic;
    private readonly HashSet<Asset>? set;

    internal Blobs(Mode mode)
    {
        if (mode == Mode.Generic) generic = new();
        else if (mode == Mode.Set) set = new(ExactBytes);
        else store = new(mode switch
        {
            Mode.None => Policy.Copy,
            Mode.Bcl => Policy.Bcl,
            Mode.Adaptive => Policy.Adaptive,
            Mode.StrictPre => Policy.Strong,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        }, minimum: 256);
    }

    // Header and length are constant in each batch. Sample the same 24
    // positions as #75. The index is only a hint, never proof of equality.
    private static int Sample(Asset a)
    {
        if (a.Length <= 24) return a.Length;
        Span<byte> key = stackalloc byte[24];
        for (int i = 0; i < 8; i++)
        {
            key[i] = a[i];
            key[i + 8] = a[a.Length / 2 - 4 + i];
            key[i + 16] = a[a.Length - 8 + i];
        }
        var hash = new HashCode();
        hash.AddBytes(key);
        return hash.ToHashCode();
    }

    internal Asset[] Map(byte[][] files)
    {
        var output = new Asset[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            var bytes = files[i];
            if (store != null) output[i] = store.Read(Tag, bytes);
            else
            {
                var asset = new Asset(Tag, bytes);
                if (generic != null) output[i] = generic.Intern(asset, ExactBytes);
                else if (set!.TryGetValue(asset, out var hit)) output[i] = hit;
                else { set.Add(asset); output[i] = asset; }
            }
        }
        return output;
    }

    internal static readonly Mode[] Modes =
        [Mode.None, Mode.Set, Mode.Generic, Mode.StrictPre, Mode.Bcl, Mode.Adaptive];

    internal static void Verify(Asset actual, byte[] expected)
    {
        Require(actual.Metadata == Tag && actual.Length == expected.Length);
        for (int i = 0; i < expected.Length; i++) Require(actual[i] == expected[i]);
    }

    internal static void Check(Format format)
    {
        var a = new byte[512];
        var b = new byte[512];
        b[21] = 1; // outside the sampled positions
        byte[][] original = [a, b, a, b, a, b];
        var wire = Wire.Pack(format, new Files { Buffers = original });
        foreach (var mode in Modes)
        {
            var decoded = Wire.Unpack<Files>(format, wire).Buffers;
            var result = new Blobs(mode).Map(decoded);
            decoded[0][0] = 42;
            for (int i = 0; i < original.Length; i++) Verify(result[i], original[i]);
            Require(!ReferenceEquals(result[2], result[3]));
            Require(ReferenceEquals(result[2], result[4]) == (mode != Mode.None));
            Require(ReferenceEquals(result[3], result[5]) == (mode != Mode.None));
            Require(ReferenceEquals(result[0], result[2]) == (mode is not (Mode.None or Mode.Adaptive)));
        }
    }
}
