using Hangfire;
using Hangfire.Common;
using Hangfire.States;

namespace LeaveNow.Tests;

/// <summary>Records queued Hangfire jobs instead of running them, so tests never start Chrome or call Claude.</summary>
public sealed class RecordingJobClient : IBackgroundJobClient
{
    public List<Job> Created { get; } = [];

    public string Create(Job job, IState state)
    {
        Created.Add(job);
        return Created.Count.ToString();
    }

    public bool ChangeState(string jobId, IState state, string expectedState) => true;
}
