namespace LeaveNow.Core.Discovery;

public interface IRandom
{
    /// <summary>A value from 0 (inclusive) to 1 (exclusive).</summary>
    double NextDouble();
}
