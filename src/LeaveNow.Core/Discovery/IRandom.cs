namespace LeaveNow.Core.Discovery;

/// <summary>Randomness for pacing, injected so tests can pin it.</summary>
public interface IRandom
{
    /// <summary>A value from 0 (inclusive) to 1 (exclusive).</summary>
    double NextDouble();
}
