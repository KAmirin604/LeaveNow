using System.Reflection;
using Hangfire;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public class BrowserQueueTests
{
    /// <summary>
    /// Chrome locks its profile folder, so every job that drives the browser must run on the single-worker browser
    /// queue, and a failed browser job must not retry on its own (a retry is another round of page loads).
    /// </summary>
    [Fact]
    public void Every_browser_job_runs_on_the_browser_queue_without_automatic_retries()
    {
        var browserJobMethods = typeof(DiscoveryJobs).Assembly.GetTypes()
            .Where(type => type.IsPublic && type.Name.EndsWith("Jobs", StringComparison.Ordinal))
            .Where(type => type.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.ParameterType == typeof(IBrowserSession) || parameter.ParameterType == typeof(DiscoveryRunner)))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .ToList();

        Assert.NotEmpty(browserJobMethods);
        Assert.All(browserJobMethods, method =>
        {
            Assert.Equal(BrowserQueue.Name, method.GetCustomAttribute<QueueAttribute>()?.Queue);
            Assert.Equal(0, method.GetCustomAttribute<AutomaticRetryAttribute>()?.Attempts);
        });
    }
}
