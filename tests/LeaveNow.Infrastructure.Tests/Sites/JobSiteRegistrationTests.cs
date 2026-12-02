using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class JobSiteRegistrationTests
{
    private static List<IJobSite> ResolveSites(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetServices<IJobSite>().ToList();
    }

    [Fact]
    public void Without_a_fixture_file_the_app_scans_linkedin_and_jobstreet()
    {
        var sites = ResolveSites([]);

        Assert.Collection(
            sites,
            site => Assert.IsType<LinkedInSite>(site),
            site => Assert.IsType<JobStreetSite>(site));
    }

    [Fact]
    public void With_a_fixture_file_only_the_fixture_sites_are_scanned()
    {
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-sites-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "JobStreet": { "pages": [] } }""");
        try
        {
            var sites = ResolveSites(new() { ["Discovery:FixtureFile"] = path });

            var site = Assert.Single(sites);
            Assert.IsType<FixtureJobSite>(site);
            Assert.Equal(JobSource.JobStreet, site.Source);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
