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
public sealed class FollowUp
{
    // Follow-up probe. A failed attempt can leave the backing store incomplete.
    [TestMethod]
    public void RevertingAfterPartialWriteRestoresStoredValue()
    {
        var location = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var app = new Mock<IApplicationInfoService>();
        app.SetupGet(x => x.ConfigDirectory).Returns(location);
        var data = new SettingsModel { SingleClickActivates = false }.NormalizePinnedCommands();
        var storage = new Mock<IPersistenceService>();
        storage.Setup(x => x.Load(It.IsAny<string>(), It.IsAny<JsonTypeInfo<SettingsModel>>())).Returns(data);
        bool? stored = data.SingleClickActivates;
        var writes = 0;
        storage.Setup(x => x.Save(It.IsAny<SettingsModel>(), It.IsAny<string>(), It.IsAny<JsonTypeInfo<SettingsModel>>()))
            .Returns((SettingsModel current, string path, JsonTypeInfo<SettingsModel> _) =>
            {
                Assert.AreEqual(Path.Combine(location, "settings.json"), path);
                if (++writes == 1)
                {
                    stored = null;
                    return false;
                }

                stored = current.SingleClickActivates;
                return true;
            });
        var service = new SettingsService(storage.Object, app.Object);
        service.UpdateSettings(s => s with { SingleClickActivates = true });
        Assert.IsTrue(service.Settings.SingleClickActivates);
        Assert.IsNull(stored);
        service.UpdateSettings(s => s with { SingleClickActivates = false });
        Assert.IsFalse(service.Settings.SingleClickActivates);
        Assert.AreEqual((bool?)false, stored);
        Assert.AreEqual(2, writes);
        service.UpdateSettings(s => s);
        Assert.AreEqual(2, writes);
    }
}
