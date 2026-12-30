using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Umbraco.Cms.Core.Configuration.Models;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Infrastructure.BackgroundJobs;
using Umbraco.Cms.Infrastructure.BackgroundJobs.Jobs.DistributedJobs;
using Umbraco.Cms.Infrastructure.Models;
using Umbraco.Cms.Infrastructure.Persistence.Repositories;
using Umbraco.Cms.Infrastructure.Services.Implement;

namespace Umbraco.Cms.Tests.UnitTests;

[TestFixture]
public sealed class PilotAcceptanceRoute
{
    [Test]
    public async Task OnlyTheAlignedJobCanBeTakenAfterCrossingTheHour()
    {
        var options = new Mock<IOptionsMonitor<ScheduledPublishingSettings>>();
        options.SetupGet(m => m.CurrentValue).Returns(new ScheduledPublishingSettings());
        var scope = new Mock<ICoreScopeProvider> { DefaultValue = DefaultValue.Mock };
        IDistributedBackgroundJob publishing = new ScheduledPublishingJob(
            Mock.Of<IContentService>(), Mock.Of<IUmbracoContextFactory>(),
            NullLogger<ScheduledPublishingJob>.Instance, Mock.Of<IServerMessenger>(),
            scope.Object, TimeProvider.System, options.Object);
        Assert.That(publishing.AlignToClock, Is.False);

        var hour = TimeSpan.FromHours(1);
        options.SetupGet(m => m.CurrentValue).Returns(new ScheduledPublishingSettings { Period = hour, AlignToClock = true });
        Assert.That(publishing.Period, Is.EqualTo(hour));
        Assert.That(publishing.AlignToClock, Is.True);
        var other = Mock.Of<IDistributedBackgroundJob>(j => j.Name == "hourly" && j.Period == hour && j.AlignToClock == false);

        var repository = new Mock<IDistributedJobRepository>();
        var service = new DistributedJobService(scope.Object, repository.Object,
            new[] { other, publishing }, NullLogger<DistributedJobService>.Instance, Options.Create(new DistributedJobSettings()));

        var start = DateTime.UtcNow;
        var boundary = start.Date.AddHours(start.Hour);
        var finish = boundary.AddTicks(-1);
        var early = new DistributedBackgroundJobModel { Name = other.Name, LastRun = finish, Period = hour };
        var ready = new DistributedBackgroundJobModel { Name = publishing.Name, LastRun = finish, Period = hour };
        repository.Setup(r => r.GetAll()).Returns(new[] { early, ready });
        repository.Setup(r => r.GetByName(publishing.Name)).Returns(ready);

        var taken = await service.TryTakeRunnableAsync();
        var retry = await service.TryTakeRunnableAsync();
        if (DateTime.UtcNow >= boundary.AddHours(1) || DateTime.UtcNow < boundary)
        {
            Assert.Inconclusive("Wall clock left the observation window. Repeat in a single UTC hour.");
        }

        Assert.That(taken, Is.SameAs(publishing));
        Assert.That(retry, Is.Null);
        Assert.That(early.IsRunning, Is.False);
        Assert.That(early.LastRun, Is.EqualTo(finish));
        Assert.That(ready.IsRunning, Is.True);
        Assert.That(ready.LastRun, Is.EqualTo(finish));
        repository.Verify(r => r.Update(It.IsAny<DistributedBackgroundJobModel>()), Times.Once());
        await service.FinishAsync(publishing.Name);
        Assert.That(ready.IsRunning, Is.False);
        Assert.That(ready.LastRun, Is.GreaterThanOrEqualTo(boundary));
        repository.Verify(r => r.Update(ready), Times.Exactly(2));
    }
}
