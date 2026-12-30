using System.Collections;
using Entry = System.Collections.Generic.KeyValuePair<int, int>;

internal static class Cases
{
    public static void Run(Type inputs)
    {
        var text = inputs.GetMethod("Text")!.CreateDelegate<Func<string?, bool, string>>();
        var map = inputs.GetMethod("Map")!.CreateDelegate<Func<IEnumerable<Entry>?, int, int>>();
        var decide = inputs.GetMethod("Decide")!.CreateDelegate<Func<bool, int, int>>();
        if (decide(false, 13) != 0 || decide(true, 13) != 13)
            throw new InvalidOperationException("Capacity must ignore the number when no count is available.");

        foreach (var (id, expected) in new (string?, string)[]
        {
            ("a", "catalog:a/local"), ("日/%", "catalog:%E6%97%A5%2F%25/local"),
            ("\uD800", "EncoderFallbackException"), (null, "NullReferenceException")
        })
        {
            foreach (var narrow in new[] { false, true })
                Require(Capture(() => text(id, narrow)), expected);
            Console.WriteLine($"PASS catalog original + boundary {expected}");
        }

        Compare("read-only first", log => new Dual(log, false), "7", "read");
        Compare("read-only throws", log => new Dual(log, true), "NotSupportedException", "read");
        Compare("collection fallback", log => new Counted(log), "5", "count");
        Compare("unknown count", log => new Unknown(log), "0", "");
        Compare("null", _ => null, "ArgumentNullException", "");
        var calls = new List<string>();
        Require(Capture(() => map(new Unknown(calls), 2)), "InvalidOperationException");
        Require(string.Join(",", calls), "enumerate");
        Console.WriteLine("PASS replacing the probe with Count() starts enumeration and throws");

        void Compare(string title, Func<List<string>, IEnumerable<Entry>?> create, string expected, string trace)
        {
            foreach (int mode in new[] { 0, 1 })
            {
                var log = new List<string>();
                Require(Capture(() => map(create(log), mode)), expected);
                Require(string.Join(",", log), trace);
            }
            Console.WriteLine($"PASS {title} original + boundary {expected} calls=[{trace}]");
        }
    }

    private static string Capture(Func<object> call)
    {
        try { return call().ToString()!; }
        catch (Exception e) { return e.GetType().Name; }
    }

    private static void Require(string actual, string expected)
    {
        if (actual != expected) throw new InvalidOperationException($"Expected {expected}, got {actual}");
    }

    private class Unknown(List<string> calls) : IEnumerable<Entry>
    {
        protected List<string> Calls { get; } = calls;
        public IEnumerator<Entry> GetEnumerator()
        {
            Calls.Add("enumerate");
            throw new InvalidOperationException();
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private class Counted(List<string> calls) : Unknown(calls), ICollection<Entry>
    {
        public int Count { get { Calls.Add("count"); return 5; } }
        public bool IsReadOnly => true;
        public void Add(Entry item) => throw new NotSupportedException();
        public bool Remove(Entry item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(Entry item) => throw new NotSupportedException();
        public void CopyTo(Entry[] data, int index) => throw new NotSupportedException();
    }

    private sealed class Dual(List<string> calls, bool fail) : Counted(calls), IReadOnlyCollection<Entry>
    {
        int IReadOnlyCollection<Entry>.Count
        {
            get
            {
                Calls.Add("read");
                return fail ? throw new NotSupportedException() : 7;
            }
        }
    }
}
