using LeaveNow.Infrastructure.Browser;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class FakeBrowserSession : IBrowserSession
{
    public List<string> DebugCaptures { get; } = [];
    public List<Uri> LoginPagesOpened { get; } = [];

    public Task<IPage> PageAsync() => throw new NotSupportedException("Automated tests never open Chrome.");

    public Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken)
    {
        DebugCaptures.Add(label);
        return Task.FromResult<string?>($"debug/{label}");
    }

    public Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken)
    {
        LoginPagesOpened.Add(loginUrl);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
