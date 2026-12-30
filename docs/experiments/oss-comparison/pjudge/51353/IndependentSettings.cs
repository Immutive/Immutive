using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization.Metadata;
using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Comparison502;

[TestClass]
public sealed class IndependentSettings
{
    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ForcedWriteThenConditionalRetry(bool firstWriteSucceeds)
    {
        var location = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var app = new Mock<IApplicationInfoService>();
        app.SetupGet(x => x.ConfigDirectory).Returns(location);
        var storage = new Mock<IPersistenceService>();
        var initial = new SettingsModel { SingleClickActivates = false }.NormalizePinnedCommands();
        storage.Setup(x => x.Load(It.IsAny<string>(), It.IsAny<JsonTypeInfo<SettingsModel>>())).Returns(initial);
        var writes = new List<bool>();
        storage.Setup(x => x.Save(It.IsAny<SettingsModel>(), It.IsAny<string>(), It.IsAny<JsonTypeInfo<SettingsModel>>()))
            .Returns((SettingsModel current, string path, JsonTypeInfo<SettingsModel> _) =>
            {
                Assert.AreEqual(Path.Combine(location, "settings.json"), path);
                writes.Add(current.SingleClickActivates);
                return firstWriteSucceeds || writes.Count > 1;
            });
        ISettingsService service = new SettingsService(storage.Object, app.Object);
        var notified = new List<bool>();
        service.SettingsChanged += (_, state) => notified.Add(state.SingleClickActivates);

        service.UpdateSettings(s => s with { SingleClickActivates = false }, true);
        Assert.AreEqual(0, writes.Count);
        service.Save(false);
        Assert.AreEqual(1, writes.Count);
        service.UpdateSettings(s => s, false);
        Assert.AreEqual(firstWriteSucceeds ? 1 : 2, writes.Count);
        service.UpdateSettings(s => s with { SingleClickActivates = true }, true);
        service.UpdateSettings(s => s, true);
        service.UpdateSettings(s => s with { SingleClickActivates = false }, false);
        CollectionAssert.AreEqual(
            firstWriteSucceeds ? new[] { false, true, false } : new[] { false, false, true, false },
            writes.ToArray());
        CollectionAssert.AreEqual(new[] { false, true, true }, notified.ToArray());
        Assert.IsFalse(service.Settings.SingleClickActivates);
    }
}
