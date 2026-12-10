using LeaveNow.Infrastructure.Browser;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class FakeBrowserSession : IBrowserSession
{
    public List<string> DebugCaptures { get; } = [];
    public List<Uri> LoginPagesOpened { get; } = [];
    public List<Uri> PagesLoaded { get; } = [];
    public Dictionary<string, LoadedPage> Pages { get; } = [];

    public Task<IPage> PageAsync() => throw new NotSupportedException("Automated tests never open Chrome.");

    public Task<LoadedPage> LoadPageAsync(Uri url, CancellationToken cancellationToken)
    {
        PagesLoaded.Add(url);
        return Pages.TryGetValue(url.AbsoluteUri, out var page)
            ? Task.FromResult(page)
            : Task.FromException<LoadedPage>(new TimeoutException($"No page at {url}."));
    }

    public Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken)
    {
        DebugCaptures.Add(label);
        return Task.FromResult<string?>($"debug/{label}");
    }

    /// <summary>What each call to <see cref="CurrentPageAsync"/> sees, in turn: a page, null for a closed window, or an exception.</summary>
    public Queue<object?> CurrentPages { get; } = [];

    public bool WindowShown { get; private set; }

    public Task<LoadedPage?> CurrentPageAsync() => CurrentPages.Count == 0
        ? Task.FromResult<LoadedPage?>(null)
        : CurrentPages.Dequeue() switch
        {
            Exception exception => Task.FromException<LoadedPage?>(exception),
            var page => Task.FromResult((LoadedPage?)page),
        };

    public byte[]? Screenshot { get; set; }

    public Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken) => Task.FromResult(Screenshot);

    public Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken)
    {
        LoginPagesOpened.Add(loginUrl);
        return Task.CompletedTask;
    }

    public Task ShowWindowAsync()
    {
        WindowShown = true;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
