using LeaveNow.Core.Discovery;

namespace LeaveNow.Tests;

public sealed class FixedRandom(double value) : IRandom
{
    public double NextDouble() => value;
}
