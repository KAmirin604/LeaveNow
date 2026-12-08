using System.Globalization;

namespace LeaveNow.Core.Notifications;

/// <summary>The buttons on a job alert (design §4 step 4), a tailored resume and an apply result (design §6).</summary>
public enum JobChoice
{
    Go,
    NoGo,
    Later,
    Cancel,
    Retry,
    /// <summary>"I applied" on an Apply yourself or failed message.</summary>
    Applied,
    /// <summary>Gives up on the job, so it never holds the queue or comes back in /manual.</summary>
    Drop,
}

/// <summary>What a button carries (design §6): <c>go:{id}</c>, <c>nogo:{id}</c>, <c>later:{id}</c>, <c>cancel:{id}</c>, <c>retry:{id}</c>, <c>done:{id}</c> or <c>drop:{id}</c>.</summary>
public sealed record CallbackData(JobChoice Choice, int JobId)
{
    private static readonly IReadOnlyDictionary<JobChoice, string> Verbs = new Dictionary<JobChoice, string>
    {
        [JobChoice.Go] = "go",
        [JobChoice.NoGo] = "nogo",
        [JobChoice.Later] = "later",
        [JobChoice.Cancel] = "cancel",
        [JobChoice.Retry] = "retry",
        [JobChoice.Applied] = "done",
        [JobChoice.Drop] = "drop",
    };

    public override string ToString() => $"{Verbs[Choice]}:{JobId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Null for anything that isn't one of the buttons, so a forged or broken callback is ignored rather than thrown on.</summary>
    public static CallbackData? Parse(string? data)
    {
        if (data?.Split(':') is not [var verb, var id]
            || !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var jobId)
            || jobId <= 0)
        {
            return null;
        }

        foreach (var (choice, name) in Verbs)
        {
            if (name == verb)
            {
                return new CallbackData(choice, jobId);
            }
        }

        return null;
    }
}
