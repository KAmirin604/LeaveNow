using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>An apply form went somewhere LeaveNow won't submit from. Nothing was submitted.</summary>
public sealed class ApplyFormException(string message) : Exception(message);

public static class ApplyFormRunner
{
    public const int MaxSteps = 12;

    public static async Task<ApplyResult> RunAsync(
        IApplyForm form, AnswerResolver answers, ResumeFile resume, bool dryRun, Func<CancellationToken, Task> recordSubmitBeforePressing, CancellationToken cancellationToken)
    {
        var uploaded = false;
        var wroteCoverLetter = false;
        var page = await form.ReadAsync(cancellationToken);
        for (var step = 1; step <= MaxSteps; step++)
        {
            page = await CorrectAsync(form, page, cancellationToken);
            switch (page.Kind)
            {
                case ApplyStepKind.Questions:
                    if (page.CoverLetter is { } shown)
                    {
                        page = await ChooseCoverLetterAsync(form, page, shown, resume.CoverLetter, cancellationToken);
                        wroteCoverLetter = resume.CoverLetter is not null;
                    }

                    if (page.Problem is { } problem)
                    {
                        throw new ApplyFormException($"The form shows an error: {problem}");
                    }

                    switch (answers.Fill(page.Step))
                    {
                        case StepFill.Unknown unknown:
                            await form.PressAsync(FormButton.Close, cancellationToken);
                            return new ApplyResult.NeedsAnswers(unknown.Fields);
                        case StepFill.Ready ready:
                            uploaded |= await FillAsync(form, ready.Fields, resume, uploaded, cancellationToken) == ResumeUploadOnStep.UploadedNow;
                            break;
                    }

                    page = await NextAsync(form, page, cancellationToken);
                    break;
                case ApplyStepKind.Review:
                    if (page.Step.Fields.Count > 0)
                    {
                        switch (answers.Fill(page.Step))
                        {
                            case StepFill.Unknown unknown:
                                await form.PressAsync(FormButton.Close, cancellationToken);
                                return new ApplyResult.NeedsAnswers(unknown.Fields);
                            case StepFill.Ready ready:
                                uploaded |= await FillAsync(form, ready.Fields, resume, uploaded, cancellationToken) == ResumeUploadOnStep.UploadedNow;
                                break;
                        }

                        page = await form.ReadAsync(cancellationToken);
                    }

                    CheckReview(page, resume, uploaded, wroteCoverLetter);
                    if (dryRun)
                    {
                        var shot = await form.ScreenshotAsync(cancellationToken);
                        await form.PressAsync(FormButton.Close, cancellationToken);
                        return new ApplyResult.StoppedBeforeSubmit(shot ?? []);
                    }

                    await recordSubmitBeforePressing(cancellationToken);
                    return await SubmitAsync(form, cancellationToken);
                case ApplyStepKind.Success:
                    throw new ApplyFormException("The site shows a submitted application before LeaveNow pressed Submit.");
                default:
                    throw new ApplyFormException($"Unrecognised form step: {page.Problem ?? "unknown"}");
            }
        }

        throw new ApplyFormException($"The form had more than {MaxSteps} steps.");
    }

    private static async Task<ApplyPage> CorrectAsync(IApplyForm form, ApplyPage page, CancellationToken cancellationToken)
    {
        if (page.Corrections.Count == 0)
        {
            return page;
        }

        foreach (var button in page.Corrections)
        {
            await form.PressAsync(button, cancellationToken);
        }

        var corrected = await form.ReadAsync(cancellationToken);
        return corrected.Corrections.Count == 0
            ? corrected
            : throw new ApplyFormException($"Couldn't set the form's defaults: {string.Join(", ", corrected.Corrections)} still needed.");
    }

    private static async Task<ApplyPage> ChooseCoverLetterAsync(
        IApplyForm form, ApplyPage page, CoverLetterChoice shown, string? text, CancellationToken cancellationToken)
    {
        var wanted = text is null ? CoverLetterChoice.LeftOut : CoverLetterChoice.Written;
        if (shown == wanted && text is null)
        {
            return page;
        }

        if (shown != wanted)
        {
            await form.PressAsync(text is null ? FormButton.NoCoverLetter : FormButton.WriteCoverLetter, cancellationToken);
        }

        if (text is not null)
        {
            await form.WriteCoverLetterAsync(text, cancellationToken);
        }

        var after = await form.ReadAsync(cancellationToken);
        return after.CoverLetter == wanted
            ? after
            : throw new ApplyFormException($"Couldn't set the cover letter to {wanted}: the form shows {after.CoverLetter?.ToString() ?? "no choice"}.");
    }

    private enum ResumeUploadOnStep
    {
        NotUploaded,
        UploadedNow,
    }

    private static async Task<ResumeUploadOnStep> FillAsync(IApplyForm form, IReadOnlyList<FilledField> fields, ResumeFile resume, bool uploaded, CancellationToken cancellationToken)
    {
        var uploadedNow = false;
        foreach (var (field, answer) in fields)
        {
            if (field.Kind == FieldKind.File)
            {
                if (!uploaded && !uploadedNow)
                {
                    await UploadAsync(form, field, resume, cancellationToken);
                    uploadedNow = true;
                }

                continue;
            }

            if (answer.Value != field.Value)
            {
                await form.FillAsync(field, answer.Value, cancellationToken);
            }
        }

        return uploadedNow ? ResumeUploadOnStep.UploadedNow : ResumeUploadOnStep.NotUploaded;
    }

    private static async Task UploadAsync(IApplyForm form, FormField field, ResumeFile resume, CancellationToken cancellationToken)
    {
        var size = new FileInfo(resume.Path).Length;
        if (size > ResumeFile.MaxBytes)
        {
            throw new ApplyFormException($"The tailored PDF is {size / 1024} KB, over the sites' 2 MB limit.");
        }

        await form.UploadResumeAsync(resume, cancellationToken);
        var after = await form.ReadAsync(cancellationToken);
        var chosen = after.Step.Fields.FirstOrDefault(f => f.Id == field.Id)?.Value;
        if (!string.Equals(chosen, resume.UploadName, StringComparison.Ordinal))
        {
            throw new ApplyFormException($"After the upload the form shows resume \"{chosen}\", not {resume.UploadName}.");
        }
    }

    private static async Task<ApplyPage> NextAsync(IApplyForm form, ApplyPage page, CancellationToken cancellationToken)
    {
        var button = page.Buttons.Contains(FormButton.Review) ? FormButton.Review
            : page.Buttons.Contains(FormButton.Next) ? FormButton.Next
            : throw new ApplyFormException("The step has neither Next nor Review.");
        await form.PressAsync(button, cancellationToken);
        var next = await form.ReadAsync(cancellationToken);
        return next.Signature == page.Signature
            ? throw new ApplyFormException($"The form stayed on the same step after {button}, so a field wasn't accepted{(next.Problem is { } problem ? $": {problem}" : ".")}")
            : next;
    }

    private static void CheckReview(ApplyPage page, ResumeFile resume, bool uploaded, bool wroteCoverLetter)
    {
        var review = page.Review ?? throw new ApplyFormException("The review step shows nothing to check.");
        if (!uploaded)
        {
            throw new ApplyFormException("The form reached review without a resume step, so the tailored PDF isn't attached.");
        }

        if (!string.Equals(review.AttachedResume, resume.UploadName, StringComparison.Ordinal))
        {
            throw new ApplyFormException($"The review shows resume \"{review.AttachedResume}\", not the uploaded {resume.UploadName}.");
        }

        if (review.Answered != review.Questions)
        {
            throw new ApplyFormException($"The review shows {review.Answered} of {review.Questions} questions answered.");
        }

        if (review.IncludesCoverLetter != wroteCoverLetter)
        {
            throw new ApplyFormException(wroteCoverLetter
                ? "The review shows no cover letter, but LeaveNow wrote one."
                : "The review includes a cover letter LeaveNow didn't write.");
        }

        if (!page.Buttons.Contains(FormButton.Submit))
        {
            throw new ApplyFormException("The review step has no Submit button.");
        }
    }

    private static async Task<ApplyResult> SubmitAsync(IApplyForm form, CancellationToken cancellationToken)
    {
        try
        {
            await form.PressAsync(FormButton.Submit, cancellationToken);
            var shot = await form.ScreenshotAsync(cancellationToken);
            var after = await form.ReadAsync(cancellationToken);
            return after.Kind == ApplyStepKind.Success
                ? new ApplyResult.Submitted(shot ?? [])
                : new ApplyResult.Unconfirmed(shot, $"After Submit the page was {Describe(after)}.");
        }
        catch (OperationCanceledException cancelled)
        {
            return await UnconfirmedAfterSubmitAsync(form, cancelled);
        }
        catch (Exception exception)
        {
            return await UnconfirmedAfterSubmitAsync(form, exception);
        }
    }

    private static async Task<ApplyResult> UnconfirmedAfterSubmitAsync(IApplyForm form, Exception exception) =>
        new ApplyResult.Unconfirmed(await ScreenshotOrNullAsync(form), $"Submit was pressed and then: {exception.Message}");

    private static string Describe(ApplyPage page) => page.Kind switch
    {
        ApplyStepKind.Review => "still the review step",
        ApplyStepKind.Questions => "a form step again" + (page.Problem is { } problem ? $" ({problem})" : ""),
        _ => "not recognised" + (page.Problem is { } why ? $" ({why})" : ""),
    };

    private static async Task<byte[]?> ScreenshotOrNullAsync(IApplyForm form)
    {
        try
        {
            return await form.ScreenshotAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
