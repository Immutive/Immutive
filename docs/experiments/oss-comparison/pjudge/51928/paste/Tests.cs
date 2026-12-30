using Microsoft.VisualStudio.TestTools.UnitTesting;

internal static partial class Paste
{
    public static readonly List<string> Events = new();
    public static int Failures;

    public sealed class DataPackage(bool present)
    {
        public DataPackage GetView() => this;
        public Task<bool> HasUsableDataAsync()
        {
            Events.Add("check");
            return Task.FromResult(present);
        }
        public override string ToString() => "never-log-sample";
    }
    private static class Logger
    {
        public static void LogTrace() { }
        public static void LogInfo(string text) => Events.Add("info:" + text);
        public static void LogError(string text, Exception error) => Events.Add("failure");
    }
    private static class Clipboard
    {
        public static void SetContent(DataPackage data) => Events.Add("set");
        public static void Flush()
        {
            Events.Add("flush");
            if (--Failures >= 0) throw new InvalidOperationException();
        }
    }
    private static Task<bool> FlushAsync() => Task.FromResult(Flush());
    private static void SendPasteKeyCombination() => Events.Add("key");
}

[TestClass, DoNotParallelize]
public sealed class Ordering
{
    [DataTestMethod]
    [DataRow(false, 0)]
    [DataRow(true, 0)]
    [DataRow(true, 2)]
    [DataRow(true, 5)]
    public async Task ValidationAndRetries(bool valid, int failures)
    {
        var trace = Paste.Events;
        trace.Clear();
        Paste.Failures = failures;
        await Paste.TryCopyPasteAsync(new Paste.DataPackage(valid), () => trace.Add("copied"));
        var expected = new List<string> { "check" };
        if (valid)
        {
            expected.Add("set");
            expected.AddRange(Enumerable.Repeat("flush", Math.Min(failures + 1, 5)));
            if (failures == 5) expected.Add("failure");
            expected.AddRange(["copied", "key"]);
        }
        CollectionAssert.AreEqual(expected, trace.Where(e => !e.StartsWith("info:")).ToList());
        var info = trace.Where(e => e.StartsWith("info:")).ToList();
        Assert.IsFalse(info.Any(e => e.Contains("never-log-sample")));
        Assert.IsTrue(info.Count >= (valid ? 3 : 1));
        StringAssert.Contains(info[0], valid.ToString());
        Assert.AreEqual(1, trace.IndexOf(info[0]));
        if (!valid) return;
        Assert.IsTrue(trace.IndexOf(info[1]) > trace.IndexOf("set") && trace.IndexOf(info[1]) < trace.IndexOf("flush"));
        StringAssert.Contains(info.Last(), (failures < 5).ToString());
        Assert.IsTrue(trace.IndexOf(info.Last()) > trace.LastIndexOf("flush") && trace.IndexOf(info.Last()) < trace.IndexOf("copied"));
    }
}
