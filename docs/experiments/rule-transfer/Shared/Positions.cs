// Bucket counts already determine whether the page has a suffix and its size.
// Store only offsets of non-modal rows, grouped by bucket in ascending order.
internal static class Positions
{
    const int Limit = 16;

    static int Mode(int[] counts, int length)
    {
        if ((uint)length > 256 || counts.Length is < 1 or > 8)
            throw new InvalidDataException("Invalid page size or bucket count");
        int mode = 0, left = length;
        for (int b = 0; b < counts.Length; b++)
        {
            if ((uint)counts[b] > left) throw new InvalidDataException("Invalid bucket size");
            left -= counts[b];
            if (counts[b] > counts[mode]) mode = b; // keep the first on ties
        }
        if (left != 0) throw new InvalidDataException("Incomplete page");
        return mode;
    }

    public static void Append(List<byte> output, int[] counts, ReadOnlySpan<byte> bins)
    {
        int mode = Mode(counts, bins.Length);
        Span<int> starts = stackalloc int[8], used = stackalloc int[8];
        used.Clear();
        int size = 0;
        for (int b = 0; b < counts.Length; b++)
        {
            starts[b] = size;
            if (b != mode) size += counts[b];
        }
        Span<byte> offsets = stackalloc byte[Limit];
        for (int i = 0; i < bins.Length; i++)
        {
            int b = bins[i];
            if (b >= counts.Length || used[b] == counts[b])
                throw new InvalidDataException("Rows disagree with bucket counts");
            if (size <= Limit && b != mode) offsets[starts[b] + used[b]] = (byte)i;
            used[b]++;
        }
        if (size <= Limit) output.AddRange(offsets[..size]);
    }

    public static int? Validate(int[] counts, int length, byte[] input, ref int cursor)
    {
        int mode = Mode(counts, length);
        if ((uint)cursor > input.Length) throw new InvalidDataException("Invalid cursor");
        int size = length - counts[mode];
        if (size > Limit) return null;
        if (size > input.Length - cursor) throw new InvalidDataException("Truncated positions");
        Span<ulong> seen = stackalloc ulong[4];
        seen.Clear();
        int pos = cursor;
        for (int b = 0; b < counts.Length; b++)
        {
            if (b == mode) continue;
            int previous = -1;
            for (int i = 0; i < counts[b]; i++)
            {
                int offset = input[pos++];
                ulong bit = 1UL << (offset & 63);
                if (offset >= length || offset <= previous || (seen[offset >> 6] & bit) != 0)
                    throw new InvalidDataException("Out-of-range, unordered or repeated position");
                seen[offset >> 6] |= bit;
                previous = offset;
            }
        }
        cursor = pos;
        return mode;
    }

    public static int[]? Decode(int[] counts, int length, byte[] input, ref int cursor)
    {
        int pos = cursor;
        if (Validate(counts, length, input, ref cursor) is not int mode) return null;
        var result = new int[length];
        Array.Fill(result, mode);
        for (int b = 0; b < counts.Length; b++)
            if (b != mode)
                for (int i = 0; i < counts[b]; i++) result[input[pos++]] = b;
        return result;
    }

    public static void Check()
    {
        static void Require(bool ok)
        {
            if (!ok) throw new InvalidOperationException("Position check failed");
        }
        var output = new List<byte>();
        Append(output, [0], []);
        Append(output, [0, 3], [1, 1, 1]);
        Append(output, [2, 2, 1], [2, 1, 0, 1, 0]);
        Append(output, [17, 17], new byte[17].Concat(Enumerable.Repeat((byte)1, 17)).ToArray());
        Require(output.SequenceEqual(new byte[] { 1, 3, 0 }));
        byte[] rare = [0, 1, 2, 3, 63, 64, 65, 66, 127, 128, 129, 130, 191, 192, 193, 255];
        var full = new byte[256];
        foreach (int i in rare) full[i] = 7;
        int[] histogram = [240, 0, 0, 0, 0, 0, 0, 16];
        Append(output, histogram, full);
        var data = output.ToArray();
        Require(data.Length == 19 && data.AsSpan(3).SequenceEqual(rare));
        int cursor = 0;
        Require(Decode([0], 0, data, ref cursor) is { Length: 0 });
        Require(Decode([0, 3], 3, data, ref cursor)!.SequenceEqual([1, 1, 1]) && cursor == 0);
        Require(Decode([2, 2, 1], 5, data, ref cursor)!.SequenceEqual([2, 1, 0, 1, 0]) && cursor == 3);
        Require(Decode([17, 17], 34, data, ref cursor) == null && cursor == 3);
        Require(Decode(histogram, 256, data, ref cursor)!.SequenceEqual(full.Select(x => (int)x)) &&
            cursor == data.Length);
        foreach (byte[] bad in new byte[][] { [1, 3], [1, 3, 5], [1, 1, 0], [1, 3, 1], [3, 1, 0] })
        {
            cursor = 0;
            try { Validate([2, 2, 1], 5, bad, ref cursor); }
            catch (InvalidDataException) { Require(cursor == 0); continue; }
            throw new InvalidOperationException("Malformed positions accepted");
        }
    }
}
