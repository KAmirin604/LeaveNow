using System.Text;
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Notifications;

/// <summary>
/// The tailored PDF's message (design §6 and milestone 5 decision 8): a Tailored job gets a Cancel button, and a job whose
/// claims couldn't be verified gets its claims and a Retry button.
/// </summary>
public sealed record TailoredResumeMessage(
    int JobId,
    string Title,
    string Company,
    JobStatus Status,
    IReadOnlyList<string> MissingSkills,
    IReadOnlyList<string> UnsupportedClaims,
    bool AppliesOnCompanySite = false,
    int NoteCount = 0)
{
    /// <summary>Telegram's limit for a document caption.</summary>
    public const int MaxLength = 1024;

    private const int FieldLength = 150;
    private const string TailoredTail = "\n\nLeaveNow applies with this resume soon. Tap Cancel if you no longer want this job.";
    private const string CompanySiteTail = "\n\nThis job applies on the company's website. Apply there yourself with this resume.";
    private const string FailedTail = "\n\nTap Retry to tailor it again.";

    /// <summary>The button the message carries while the job waits for it, or null once it has moved on.</summary>
    public CallbackData? Button => Status switch
    {
        JobStatus.Tailored when !AppliesOnCompanySite => new CallbackData(JobChoice.Cancel, JobId),
        JobStatus.Failed => new CallbackData(JobChoice.Retry, JobId),
        _ => null,
    };

    public string FileName => $"Resume {JobId}.pdf";

    public string CoverLetterFileName => $"Cover letter {JobId}.pdf";

    /// <summary>Plain text, sent right after the resume.</summary>
    public string CoverLetterCaption =>
        $"Cover letter for {MessageHtml.Cut(Title, FieldLength)} at {MessageHtml.Cut(Company, FieldLength)}";

    /// <param name="outcome">Shown on top once the user has tapped (see <see cref="JobDecision.Describe"/>).</param>
    public string ToCaption(string? outcome = null)
    {
        var text = new StringBuilder();
        if (outcome is not null)
        {
            text.Append("<b>").Append(MessageHtml.Escape(outcome)).Append("</b>\n\n");
        }

        var failed = UnsupportedClaims.Count > 0;
        text.Append(failed ? "<b>Resume not verified: " : "<b>Resume for ").Append(Field(Title)).Append("</b>\n").Append(Field(Company));
        if (NoteCount > 0)
        {
            text.Append("\nUpdated with your ").Append(NoteCount == 1 ? "note" : $"{NoteCount} notes").Append('.');
        }

        var tail = outcome is not null ? "" : (failed ? FailedTail : AppliesOnCompanySite ? CompanySiteTail : TailoredTail) + ReplyHint;
        var room = MaxLength - tail.Length;
        if (failed)
        {
            MessageHtml.AppendList(text, "Even after one rewrite, your profile doesn't support", UnsupportedClaims, room - 200);
        }

        MessageHtml.AppendList(text, "Missing skills (reported, not added)", MissingSkills, room);
        return text.Append(tail).ToString();
    }

    private string ReplyHint => $"\nReply to this message to change the resume. /coverletter {JobId} sends its cover letter.";

    private static string Field(string value) => MessageHtml.Escape(MessageHtml.Cut(value, FieldLength));
}
