using LeaveNow.Infrastructure.Claude;

namespace LeaveNow.Infrastructure.Tests;

/// <summary>Returns canned replies in order and records every request.</summary>
public sealed class FakeClaudeJsonClient(params string[] replies) : IClaudeJsonClient
{
    private readonly Queue<string> _replies = new(replies);

    public List<ClaudeJsonRequest> Requests { get; } = [];

    public Task<string> CompleteAsync(ClaudeJsonRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_replies.Dequeue());
    }
}
