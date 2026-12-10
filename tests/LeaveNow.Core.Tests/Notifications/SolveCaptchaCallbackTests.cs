using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;

namespace LeaveNow.Core.Tests.Notifications;

public class SolveCaptchaCallbackTests
{
    [Theory]
    [InlineData(JobSource.LinkedIn, "cap:LinkedIn")]
    [InlineData(JobSource.JobStreet, "cap:JobStreet")]
    public void Each_site_round_trips(JobSource site, string data)
    {
        var callback = new SolveCaptchaCallback(site);

        Assert.Equal(data, callback.ToString());
        Assert.Equal(callback, SolveCaptchaCallback.Parse(data));
    }

    [Theory]
    [InlineData("cap:0")]
    [InlineData("cap:linkedin")]
    [InlineData("cap:Indeed")]
    [InlineData("cap:")]
    [InlineData("cap:LinkedIn:1")]
    [InlineData("go:1")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_refused(string? data)
    {
        Assert.Null(SolveCaptchaCallback.Parse(data));
    }

    [Fact]
    public void A_job_button_never_reads_a_solve_button()
    {
        Assert.Null(CallbackData.Parse("cap:LinkedIn"));
    }
}
