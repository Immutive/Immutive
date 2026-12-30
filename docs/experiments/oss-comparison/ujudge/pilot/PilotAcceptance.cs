using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Configuration.Models;
using Umbraco.Cms.Core.Configuration.Models.Validation;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Scoping;
using Umbraco.Cms.Infrastructure.BackgroundJobs;
using Umbraco.Cms.Infrastructure.Models;
using Umbraco.Cms.Infrastructure.Persistence.Repositories;
using Umbraco.Cms.Infrastructure.Services.Implement;

namespace Umbraco.Cms.Tests.UnitTests;

[TestFixture]
public sealed class PilotAcceptance
{
    private const string Section = "Umbraco:CMS:ScheduledPublishing";
    private const string Prefix = "Configuration entry " + Section + ":Period must be ";
    private const string Positive = Prefix + "greater than zero.";
    private const string Clock = Prefix + "a whole number of seconds that divides evenly into one hour (3600 seconds) when " + Section + ":AlignToClock is enabled";
    private const long Second = TimeSpan.TicksPerSecond;

    [TestCase(long.MinValue, false, Positive)]
    [TestCase(-1L, true, Positive)]
    [TestCase(0L, true, Positive)]
    [TestCase(1L, false, null)]
    [TestCase(1L, true, Clock)]
    [TestCase(Second - 1, true, Clock)]
    [TestCase(Second + 1, true, Clock)]
    [TestCase(45 * Second, true, null)]
    [TestCase(225 * Second, true, null)]
    [TestCase(225 * Second + 1, true, Clock)]
    [TestCase(3599 * Second, true, Clock)]
    [TestCase(3601 * Second, false, null)]
    [TestCase(long.MaxValue, false, null)]
    [TestCase(long.MaxValue, true, Clock)]
    public void RuleAndRecovery(long ticks, bool align, string? diagnostic)
    {
        var validator = new ScheduledPublishingSettingsValidator();
        var model = new ScheduledPublishingSettings { Period = TimeSpan.FromTicks(ticks), AlignToClock = align };
        var result = validator.Validate(null, model);
        Assert.That(model.Period.Ticks, Is.EqualTo(ticks));
        Assert.That(model.AlignToClock, Is.EqualTo(align));
        Assert.That(result.Succeeded, Is.EqualTo(diagnostic == null));
        if (diagnostic != null)
        {
            Assert.That(result.Failed, Is.True);
            var issue = result.Failures!.Single();
            Assert.That(result.FailureMessage, Is.EqualTo(issue));
            if (diagnostic == Positive)
            {
                Assert.That(issue, Is.EqualTo(Positive));
            }
            else
            {
                Assert.That(issue, Does.StartWith(Clock));
                Assert.That(issue[Clock.Length..], Does.Match(@"\b\d+\b"));
                TestContext.WriteLine(issue);
            }
        }

        model.Period = TimeSpan.FromMinutes(12);
        Assert.That(validator.Validate("retry", model).Succeeded, Is.True);
    }

    [Test]
    public void MetadataAndLegacyJob()
    {
        Assert.That(Constants.Configuration.ConfigScheduledPublishing, Is.EqualTo(Section));
        var type = typeof(ScheduledPublishingSettings);
        Assert.That(type.GetCustomAttribute<UmbracoOptionsAttribute>()?.ConfigurationKey, Is.EqualTo(Section));
        var defaults = new ScheduledPublishingSettings();
        Assert.That(defaults.Period, Is.EqualTo(TimeSpan.FromMinutes(1)));
        Assert.That(defaults.AlignToClock, Is.False);
        Assert.That(type.GetProperty("Period")!.GetCustomAttribute<DefaultValueAttribute>()?.Value, Is.EqualTo("00:01:00"));
        Assert.That(type.GetProperty("AlignToClock")!.GetCustomAttribute<DefaultValueAttribute>()?.Value, Is.EqualTo(false));
        IDistributedBackgroundJob previous = new LegacyJob();
        Assert.That(previous.AlignToClock, Is.False);
    }

    [TestCase("00:00:48", true)]
    [TestCase("00:00:49", false)]
    public void BindOnStartup(string interval, bool accepted)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [Section + ":Period"] = interval,
            [Section + ":AlignToClock"] = "true",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        var builder = new Mock<IUmbracoBuilder>();
        builder.SetupGet(x => x.Services).Returns(services);
        builder.SetupGet(x => x.Config).Returns(config);
        builder.Object.AddConfiguration();
        Assert.That(services.Any(s => s.ServiceType == typeof(IValidateOptions<ScheduledPublishingSettings>)
            && s.Lifetime == ServiceLifetime.Singleton && s.ImplementationType == typeof(ScheduledPublishingSettingsValidator)), Is.True);
        using var provider = services.BuildServiceProvider();
        var startup = provider.GetRequiredService<IStartupValidator>();
        if (!accepted)
        {
            var error = Assert.Throws<OptionsValidationException>(() => startup.Validate());
            Assert.That(error!.Failures.Single(), Does.StartWith(Clock));
            return;
        }

        startup.Validate();
        var current = provider.GetRequiredService<IOptionsMonitor<ScheduledPublishingSettings>>().CurrentValue;
        Assert.That(current.Period, Is.EqualTo(TimeSpan.Parse(interval)));
        Assert.That(current.AlignToClock, Is.True);
    }

    [TestCase(false, -45 * Second, 0L, false)]
    [TestCase(false, -45 * Second, 1L, true)]
    [TestCase(true, -1L, 0L, true)]
    [TestCase(true, 0L, 0L, false)]
    [TestCase(true, 1L, 45 * Second - 1, false)]
    [TestCase(true, 1L, 45 * Second, true)]
    [TestCase(true, 90 * Second + 1, 90 * Second, false)]
    [TestCase(true, -180 * Second, 1L, true)]
    public void UtcMidnight(bool align, long completion, long poll, bool expected)
    {
        var midnight = new DateTime(2028, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var row = new DistributedBackgroundJobModel
        {
            Name = "rollover",
            LastRun = midnight.AddTicks(completion),
            Period = TimeSpan.FromSeconds(45),
        };
        Assert.That(DistributedJobService.IsDue(row, midnight.AddTicks(poll), align), Is.EqualTo(expected));
        Assert.That(row.LastRun, Is.EqualTo(midnight.AddTicks(completion)));
        Assert.That(row.IsRunning, Is.False);
    }

    [TestCase(true, 19, true)]
    [TestCase(true, 18, false)]
    [TestCase(false, 19, false)]
    public async Task PollIntervalWarning(bool align, int seconds, bool shouldWarn)
    {
        var trace = new Mock<ILogger<DistributedJobService>>();
        trace.Setup(x => x.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        var job = new Mock<IDistributedBackgroundJob>();
        job.SetupGet(x => x.Name).Returns("late-poll");
        job.SetupGet(x => x.Period).Returns(TimeSpan.FromSeconds(18));
        job.SetupGet(x => x.AlignToClock).Returns(align);
        var db = new Mock<IDistributedJobRepository>();
        db.Setup(x => x.GetAll()).Returns(Array.Empty<DistributedBackgroundJobModel>());
        var scopes = new Mock<ICoreScopeProvider> { DefaultValue = DefaultValue.Mock };
        var poll = new DistributedJobSettings { Period = TimeSpan.FromSeconds(seconds) };
        var service = new DistributedJobService(scopes.Object, db.Object, new[] { job.Object }, trace.Object, Options.Create(poll));
        await service.EnsureJobsAsync();
        var warnings = trace.Invocations
            .Where(x => x.Method.Name == "Log" && Equals(x.Arguments[0], LogLevel.Warning))
            .Select(x => x.Arguments[2]?.ToString()).ToArray();
        Assert.That(warnings, Has.Length.EqualTo(shouldWarn ? 1 : 0));
        if (shouldWarn)
        {
            Assert.That(warnings.Single(), Does.Contain("late-poll").And.Contain("Umbraco:CMS:DistributedJobs:Period")
                .And.Contain("00:00:18").And.Contain("00:00:19"));
        }

        db.Verify(x => x.Add(It.Is<IEnumerable<DistributedBackgroundJobModel>>(rows =>
            rows.Any(r => r.Name == "late-poll" && r.Period == TimeSpan.FromSeconds(18)))), Times.Once());
    }

    private sealed class LegacyJob : IDistributedBackgroundJob
    {
        public string Name => "legacy";
        public TimeSpan Period => TimeSpan.FromMinutes(3);
        public Task ExecuteAsync() => Task.CompletedTask;
    }
}
