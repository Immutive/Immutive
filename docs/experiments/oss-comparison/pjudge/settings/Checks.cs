using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Comparison502;

[TestClass]
public sealed class Checks
{
    private sealed class Journal : IPersistenceService
    {
        public readonly List<int> Attempts = new();
        public bool Fail { get; set; }
        public T Load<T>(string path, JsonTypeInfo<T> info) where T : new() => new();
        public bool Save<T>(T value, string path, JsonTypeInfo<T> info)
        {
            Attempts.Add(((SettingsModel)(object)value!).Revision);
            return !Fail;
        }
    }

    private readonly Journal journal = new();
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("cmdpal502-");
    private SettingsService NewService() => new(journal, new Local(dir.FullName));

    [TestCleanup]
    public void Cleanup() => dir.Delete(recursive: true);

    [TestMethod]
    public void NewCollectionAndIgnoredMemberStillNotifyOnlyOnRequest()
    {
        var service = NewService();
        List<string?> events = new();
        service.SettingsChanged += (_, s) => events.Add(s.Ephemeral);
        service.UpdateSettings(s => s with { Values = [4, 7], Ephemeral = "cold" });
        service.UpdateSettings(s => s with { Ephemeral = "warm" }, false);
        Assert.AreEqual("warm", service.Settings.Ephemeral);
        CollectionAssert.AreEqual(new[] { "cold" }, events);
        Assert.AreEqual(0, journal.Attempts.Count);
    }

    [TestMethod]
    public void RevertAndForceSave()
    {
        var service = NewService();
        service.UpdateSettings(s => s with { Revision = 1 });
        service.UpdateSettings(s => s with { Revision = 1 });
        service.UpdateSettings(s => s with { Revision = 0 });
        service.Save(false);
        CollectionAssert.AreEqual(new[] { 1, 0, 0 }, journal.Attempts);
    }

    [TestMethod]
    public void RetrySameAfterFailure()
    {
        var service = NewService();
        journal.Fail = true;
        service.UpdateSettings(s => s with { Revision = 6 });
        Assert.AreEqual(6, service.Settings.Revision);
        journal.Fail = false;
        service.UpdateSettings(s => s);
        service.UpdateSettings(s => s);
        CollectionAssert.AreEqual(new[] { 6, 6 }, journal.Attempts);
    }

    [TestMethod]
    public void RetryUnchangedAfterForcedFailure()
    {
        var service = NewService();
        journal.Fail = true;
        service.Save();
        journal.Fail = false;
        service.UpdateSettings(s => s);
        CollectionAssert.AreEqual(new[] { 0, 0 }, journal.Attempts);
    }

    [TestMethod]
    public void RealFileFailureAndRecovery()
    {
        var path = Path.Combine(dir.FullName, "occupied");
        Directory.CreateDirectory(path);
        var data = new SettingsModel { Revision = 713 };
        var meta = JsonSerializationContext.Default.SettingsModel;
        var files = new PersistenceService();
        Assert.IsFalse(files.Save(data, path, meta));
        Directory.Delete(path);
        Assert.IsTrue(files.Save(data, path, meta));
        Assert.AreEqual(713, files.Load(path, meta).Revision);
        Assert.IsFalse(files.Save(true, path, JsonSerializationContext.Default.Boolean));
        Assert.AreEqual(713, files.Load(path, meta).Revision);
    }

    [TestMethod]
    public void ConcurrentIncrementsAndLastSnapshot()
    {
        var service = NewService();
        Parallel.For(0, 32, _ => service.UpdateSettings(s => s with { Revision = s.Revision + 1 }, false));
        Assert.AreEqual(32, service.Settings.Revision);
        Assert.AreEqual(32, journal.Attempts.Last());
        Assert.IsTrue(journal.Attempts.SequenceEqual(journal.Attempts.Distinct().Order()));
    }
}
