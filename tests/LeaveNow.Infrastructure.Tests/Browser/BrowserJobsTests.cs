using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Tests.Discovery;

namespace LeaveNow.Infrastructure.Tests.Browser;

public class BrowserJobsTests
{
    [Fact]
    public async Task Opens_the_sites_login_page_for_the_user()
    {
        var browser = new FakeBrowserSession();

        await new BrowserJobs(browser).OpenLoginAsync(JobSource.LinkedIn, CancellationToken.None);

        Assert.Equal([JobSites.All[JobSource.LinkedIn].LoginUrl], browser.LoginPagesOpened);
    }
}
