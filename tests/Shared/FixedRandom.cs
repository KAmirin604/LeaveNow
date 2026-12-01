using LeaveNow.Core.Discovery;

namespace LeaveNow.Tests;

/// <summary>Returns the same value every time, so pacing decisions are predictable in tests.</summary>
public sealed class FixedRandom(double value) : IRandom
{
    public double NextDouble() => value;
}
