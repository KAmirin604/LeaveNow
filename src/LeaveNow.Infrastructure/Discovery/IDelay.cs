namespace LeaveNow.Infrastructure.Discovery;

/// <summary>Waiting between page loads, injected so tests don't sleep.</summary>
public interface IDelay
{
    Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class TaskDelay(TimeProvider clock) : IDelay
{
    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, clock, cancellationToken);
}
