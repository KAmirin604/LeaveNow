using LeaveNow.Core.Discovery;

namespace LeaveNow.Infrastructure.Discovery;

public sealed class SystemRandom : IRandom
{
    public double NextDouble() => Random.Shared.NextDouble();
}
