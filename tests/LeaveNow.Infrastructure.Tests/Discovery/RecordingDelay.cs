using LeaveNow.Infrastructure.Discovery;

namespace LeaveNow.Infrastructure.Tests.Discovery;

/// <summary>Records each pause instead of waiting.</summary>
public sealed class RecordingDelay : IDelay
{
    public List<TimeSpan> Waits { get; } = [];

    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        Waits.Add(delay);
        return Task.CompletedTask;
    }
}
