using System.Text;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Notifications;

/// <summary>
/// How an application went (design §6, milestone 6 decision 7): Applied and Dry run done with their screenshot, Failed
/// with its reason, screenshot, Retry, I applied and Drop, and Apply yourself with the link, the PDF, I applied and Drop.
/// </summary>
/// <param name="Status">The job's status now, which decides whether the button still works.</param>
public sealed record ApplyResultMessage(
    int JobId,
    string Title,
    string Company,
    string Url,
    string SiteName,
    ApplyOutcome Outcome,
    JobStatus Status,
    string? Error)
{
    /// <summary>Telegram's limit for a photo or document caption.</summary>
    public const int MaxLength = 1024;

    private const int FieldLength = 150;
    private const int ErrorLength = 400;

    /// <summary>The buttons while the job still waits on the user, in one row. Drop gives up on the job.</summary>
    public IReadOnlyList<CallbackData> Buttons => ((Outcome, Status) switch
    {
        (ApplyOutcome.Failed, JobStatus.Failed) => [JobChoice.Retry, JobChoice.Applied, JobChoice.Drop],
        (ApplyOutcome.NeedsManual or ApplyOutcome.Unconfirmed, JobStatus.NeedsManual) => [JobChoice.Applied, JobChoice.Drop],
        _ => Array.Empty<JobChoice>(),
    }).Select(choice => new CallbackData(choice, JobId)).ToList();

    public string FileName => $"Resume {JobId}.pdf";

    /// <param name="outcome">Shown on top once the user has tapped (see <see cref="JobDecision.Describe"/>).</param>
    public string ToCaption(string? outcome = null)
    {
        var text = new StringBuilder();
        if (outcome is not null)
        {
            text.Append("<b>").Append(MessageHtml.Escape(outcome)).Append("</b>\n\n");
        }

        text.Append("<b>").Append(Heading).Append(Field(Title)).Append("</b>\n").Append(Field(Company));
        text.Append("\n<a href=\"").Append(MessageHtml.Escape(Url)).Append("\">Open the listing</a>");
        switch (Outcome)
        {
            case ApplyOutcome.Failed:
                text.Append("\n\nReason: ").Append(MessageHtml.Escape(MessageHtml.Cut(Error ?? "unknown", ErrorLength)));
                text.Append(outcome is null ? "\n\nNothing was submitted. Tap Retry to try again, I applied if you applied yourself, or Drop to give up on it." : "");
                break;
            case ApplyOutcome.DryRun:
                text.Append("\n\nThe form was filled and not sent. Check the screenshot; when the fields look right, turn dry run off for ")
                    .Append(MessageHtml.Escape(SiteName)).Append(" in Settings.");
                break;
            case ApplyOutcome.NeedsManual:
                text.Append(outcome is null ? "\n\nThis job applies on another website. Apply there with the attached resume, then tap I applied. Tap Drop if you won't apply." : "");
                break;
            case ApplyOutcome.Unconfirmed:
                text.Append("\n\nLeaveNow pressed Submit but couldn't see the application go through: ")
                    .Append(MessageHtml.Escape(MessageHtml.Cut(Error ?? "unknown", ErrorLength)));
                text.Append(outcome is null
                    ? $"\n\nIt won't be submitted again. Check {MessageHtml.Escape(SiteName)}: if the job shows as applied, tap I applied; if not, apply there yourself."
                    : "");
                break;
        }

        return text.ToString();
    }

    private string Heading => Outcome switch
    {
        ApplyOutcome.Applied => "Applied: ",
        ApplyOutcome.Failed => "Couldn't apply: ",
        ApplyOutcome.DryRun => "Dry run done: ",
        ApplyOutcome.NeedsManual => "Apply yourself: ",
        ApplyOutcome.Unconfirmed => "Check this application: ",
        _ => "",
    };

    private static string Field(string value) => MessageHtml.Escape(MessageHtml.Cut(value, FieldLength));
}
