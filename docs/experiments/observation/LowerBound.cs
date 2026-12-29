// Two different masks can always be distinguished by asking for one pattern in their difference.
// Conversely the mask answers every existence question. Count only masks that can actually occur.
internal static class LowerBound
{
    public static void Run()
    {
        const int length = 1_000_000;
        const int period = 840; // Candidate only. Verify equality of the full frontiers below.
        const int sample = length % period; // 400
        var current = new HashSet<(int Mask, int Tail)>();
        var next = new HashSet<(int Mask, int Tail)>();
        var checkpoint = new HashSet<(int Mask, int Tail)>();
        var seen = new HashSet<int>();

        // Every 3-bit prefix has an empty mask, as do all shorter words.
        for (int t = 0; t < 8; t++) current.Add((0, t));
        for (int n = 3; n <= sample + period; n++)
        {
            if (n == sample) checkpoint.UnionWith(current);
            next.Clear();
            foreach (var (mask, tail) in current)
            {
                seen.Add(mask);
                for (int bit = 0; bit < 2; bit++)
                {
                    int window = tail * 2 + bit;
                    next.Add((mask | (1 << window), window & 7));
                }
            }
            if (n == sample + period) break;
            (current, next) = (next, current);
        }

        // The same set has the same successor set, so the entire future repeats.
        if (!current.SetEquals(checkpoint)) throw new InvalidOperationException("Unverified period.");
        int fixedLength = current.Select(s => s.Mask).Distinct().Count();
        if (seen.Count != 5922 || fixedLength != 5529) throw new InvalidOperationException("Mask count.");
        PackAndVerify(seen.Select(m => (ushort)m).Order().ToArray());
        static int Bits(int count) => 1 + int.Log2(count - 1);
        Console.WriteLine($"Width 4: any length {seen.Count} masks ({Bits(seen.Count)} bits), " +
            $"length {length} {fixedLength} masks ({Bits(fixedLength)} bits).");
    }

    // A rank in the shared codebook is enough for any length. Pack across byte boundaries.
    static void PackAndVerify(ushort[] codes)
    {
        const int width = 13;
        var packed = new byte[(codes.Length * width + 7) / 8];
        for (int i = 0; i < codes.Length; i++)
        {
            int rank = Array.BinarySearch(codes, codes[^(i + 1)]);
            for (int bit = 0; bit < width; bit++)
            {
                int pos = i * width + bit;
                packed[pos / 8] |= (byte)(((rank >> bit) & 1) << (pos % 8));
            }
        }
        for (int i = 0; i < codes.Length; i++)
        {
            int rank = 0;
            for (int bit = 0; bit < width; bit++)
            {
                int pos = i * width + bit;
                rank |= ((packed[pos / 8] >> (pos % 8)) & 1) << bit;
            }
            if (codes[rank] != codes[^(i + 1)]) throw new InvalidOperationException("13-bit round trip.");
        }
        Console.WriteLine($"Packed {codes.Length} snapshots into {packed.Length} B + {codes.Length * 2} B shared.");
    }
}
