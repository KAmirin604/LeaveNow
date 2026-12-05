using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// An open apply form in LeaveNow's Chrome window (milestone 6b decision 2): the thin part that reads live values,
/// fills fields, uploads the resume and presses buttons. What a step means is the site parser's job.
/// </summary>
public interface IApplyForm
{
    /// <summary>The current step, with each field's live value.</summary>
    Task<ApplyPage> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Sets <paramref name="field"/> to <paramref name="answer"/>: one of its options for a choice field, several joined by <see cref="FormField.ListSeparator"/> for a multi-select.</summary>
    Task FillAsync(FormField field, string answer, CancellationToken cancellationToken);

    /// <summary>Uploads the tailored PDF under its upload name and waits until the form shows it chosen.</summary>
    Task UploadResumeAsync(ResumeFile resume, CancellationToken cancellationToken);

    Task PressAsync(FormButton button, CancellationToken cancellationToken);

    Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken);
}
