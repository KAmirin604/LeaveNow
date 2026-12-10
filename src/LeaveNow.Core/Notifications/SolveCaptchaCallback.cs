using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Notifications;

/// <summary>The Solve it now button on a CAPTCHA pause notice: <c>cap:{site}</c>. The user solves it; LeaveNow never does.</summary>
public sealed record SolveCaptchaCallback(JobSource Site)
{
    public const string Label = "Solve it now";

    public override string ToString() => $"cap:{Site}";

    /// <summary>Null for anything else, so a forged or broken callback is ignored rather than thrown on.</summary>
    public static SolveCaptchaCallback? Parse(string? data) =>
        data?.Split(':') is ["cap", var site]
        && Enum.GetNames<JobSource>().Contains(site, StringComparer.Ordinal)
        && Enum.TryParse<JobSource>(site, out var source)
            ? new SolveCaptchaCallback(source)
            : null;
}
