using Hangfire;
using Hangfire.Storage;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LeaveNow.Api.Tests;

public class DiscoveryScheduleTests
{
    [Fact]
    public void Startup_registers_one_discovery_tick_and_another_startup_does_not_add_a_second()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Discovery:AutoScan"] = "true" });

        DiscoveryJobs.Register(factory.Services.GetRequiredService<IRecurringJobManager>(), autoScan: true);

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();
        var tick = Assert.Single(connection.GetRecurringJobs(), job => job.Id == DiscoveryJobs.RecurringJobId);
        Assert.Equal(DiscoveryJobs.TickCron, tick.Cron);
        Assert.Equal(nameof(DiscoveryJobs.TickAsync), tick.Job.Method.Name);
    }

    [Fact]
    public void With_auto_scan_off_there_is_no_discovery_tick()
    {
        using var factory = new ApiFactory();

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();

        Assert.DoesNotContain(connection.GetRecurringJobs(), job => job.Id == DiscoveryJobs.RecurringJobId);
    }

    [Fact]
    public void The_discovery_policy_can_be_tuned_from_configuration()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?>
        {
            ["Discovery:Policy:MaxNewJobsPerSiteRun"] = "5",
            ["Discovery:Policy:MinPageDelay"] = "00:00:07",
        });

        var policy = factory.Services.GetRequiredService<IOptions<DiscoveryOptions>>().Value.Policy;

        Assert.Equal(5, policy.MaxNewJobsPerSiteRun);
        Assert.Equal(TimeSpan.FromSeconds(7), policy.MinPageDelay);
        Assert.Equal(3, policy.MaxResultPages);
    }
}
