using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;

namespace LeaveNow.Core.Tailoring;

/// <summary>Writes a resume for one job from the profile, and checks what it wrote against the profile (design §3).</summary>
public interface IResumeTailor
{
    /// <param name="score">The job's full score, whose missing skills are named so they are never added.</param>
    /// <param name="unsupportedClaims">Claims the verifier caught in an earlier try, so this try avoids them.</param>
    /// <param name="notes">What the user asked for this job's resume, oldest first: emphasis and wording, never new facts.</param>
    Task<TailoredContent> TailorAsync(
        JobPosting job,
        ProfileData profile,
        FullScore? score,
        IReadOnlyList<string> unsupportedClaims,
        IReadOnlyList<string> notes,
        CancellationToken cancellationToken);

    /// <summary>The claims in <paramref name="content"/> that the profile doesn't support; empty when all are supported.</summary>
    Task<IReadOnlyList<string>> VerifyAsync(TailoredContent content, ProfileData profile, CancellationToken cancellationToken);
}

/// <summary>Lays out a finished resume as a PDF of at most two pages (decision 7), and its cover letter on one page.</summary>
public interface IResumeRenderer
{
    byte[] Render(ResumeDocument resume);

    /// <param name="date">The day the letter is dated, in the user's time zone.</param>
    byte[] RenderCoverLetter(CoverLetter letter, DateOnly date);
}
