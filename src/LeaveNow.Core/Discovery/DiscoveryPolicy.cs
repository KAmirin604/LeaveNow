using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Discovery;

/// <summary>
/// Every pacing and safety number for discovery (design §1, §4, §7) in one place. Bound from the
/// "Discovery:Policy" configuration section; the defaults are the design's values.
/// </summary>
public sealed record DiscoveryPolicy
{
    public int MinResultPages { get; init; } = 1;
    public int MaxResultPages { get; init; } = 3;
    /// <summary>New listings stored per site in one run; the rest wait for the next run.</summary>
    public int MaxNewJobsPerSiteRun { get; init; } = 15;
    public TimeSpan MinPageDelay { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan MaxPageDelay { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan MinScanInterval { get; init; } = TimeSpan.FromHours(2);
    public TimeSpan MaxScanInterval { get; init; } = TimeSpan.FromHours(4);
    /// <summary>A new listing with the same title and company as one found this recently is a repost.</summary>
    public TimeSpan RepostWindow { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan CaptchaPause { get; init; } = TimeSpan.FromHours(24);
    public int FailuresBeforePause { get; init; } = 3;

    public int PagesToRead(IRandom random) =>
        Math.Min(MaxResultPages, MinResultPages + (int)(random.NextDouble() * (MaxResultPages - MinResultPages + 1)));

    public TimeSpan NextPageDelay(IRandom random) => Between(MinPageDelay, MaxPageDelay, random);

    public TimeSpan NextScanDelay(IRandom random) => Between(MinScanInterval, MaxScanInterval, random);

    public PauseRule PauseRuleFor(SiteProblem problem) => problem switch
    {
        SiteProblem.Captcha => new PauseRule(SitePauseReason.Captcha, AfterFailures: 1, Duration: CaptchaPause),
        SiteProblem.LoggedOut => new PauseRule(SitePauseReason.LoggedOut, AfterFailures: 1, Duration: null),
        SiteProblem.PageFailed => new PauseRule(SitePauseReason.RepeatedFailures, AfterFailures: FailuresBeforePause, Duration: null),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    private static TimeSpan Between(TimeSpan min, TimeSpan max, IRandom random) => min + (max - min) * random.NextDouble();
}
