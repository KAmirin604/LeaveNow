using LeaveNow.Core.Notifications;

namespace LeaveNow.Core.Tests.Notifications;

public class CallbackDataTests
{
    [Theory]
    [InlineData(JobChoice.Go, "go:42")]
    [InlineData(JobChoice.NoGo, "nogo:42")]
    [InlineData(JobChoice.Later, "later:42")]
    public void Each_button_round_trips(JobChoice choice, string data)
    {
        var callback = new CallbackData(choice, 42);

        Assert.Equal(data, callback.ToString());
        Assert.Equal(callback, CallbackData.Parse(data));
    }

    [Theory]
    [InlineData("go:abc")]
    [InlineData("go:")]
    [InlineData("go:-1")]
    [InlineData("go:0")]
    [InlineData("go:1:2")]
    [InlineData("apply:1")]
    [InlineData("GO:1")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_refused(string? data)
    {
        Assert.Null(CallbackData.Parse(data));
    }
}
