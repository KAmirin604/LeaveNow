using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Browser;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Sites;

public sealed class LinkedInApplyForm(IBrowserSession browser, IPage page) : IApplyForm
{
    private const float StepWaitMs = 1500;
    private const float DialogWaitMs = 15000;
    private const float UploadWaitMs = 60000;

    /// <summary>Opens the job and its Easy Apply dialog. Null when the apply button opened another website instead.</summary>
    public static async Task<LinkedInApplyForm?> OpenAsync(IBrowserSession browser, JobPosting job, CancellationToken cancellationToken)
    {
        var loaded = await browser.LoadPageAsync(SitePages.OnSite(JobSource.LinkedIn, job.Url), cancellationToken);
        LinkedInPages.ThrowIfBlocked(HtmlText.Parse(loaded.Html), loaded.Url);
        var page = await browser.PageAsync();
        var apply = page.Locator(LinkedInApplyPages.ApplyButton).First;
        try
        {
            // The job page draws its buttons after it loads, so a check straight away can miss one that is coming.
            await apply.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = DialogWaitMs });
        }
        catch (TimeoutException)
        {
            throw new ApplyFormException("The job page has no Easy Apply button: it may be closed or applied to already.");
        }

        // A company-site button would share the profile with the employer and open their site, so it is never pressed.
        if (await page.Locator(LinkedInPages.CompanySiteApply).CountAsync() > 0)
        {
            return null;
        }

        var tabs = page.Context.Pages.Count;
        await apply.ClickAsync();
        try
        {
            var form = page.Locator(LinkedInApplyPages.Form).First;
            var safetyTips = page.GetByRole(AriaRole.Button, new() { Name = LinkedInApplyPages.SafetyTipsContinueText }).First;
            await form.Or(safetyTips).First.WaitForAsync(new() { Timeout = DialogWaitMs });
            if (await safetyTips.IsVisibleAsync())
            {
                await safetyTips.ClickAsync();
                await form.WaitForAsync(new() { Timeout = DialogWaitMs });
            }
        }
        catch (TimeoutException)
        {
            if (page.Context.Pages.Count > tabs)
            {
                await page.Context.Pages[^1].CloseAsync();
                return null;
            }

            throw new ApplyFormException("The Easy Apply dialog didn't open.");
        }

        return new LinkedInApplyForm(browser, page);
    }

    public async Task<ApplyPage> ReadAsync(CancellationToken cancellationToken)
    {
        var read = LinkedInApplyPages.Parse(await page.ContentAsync(), new Uri(page.Url));
        return read with { Step = await PageFields.WithLiveValuesAsync(page, read.Step) };
    }

    public Task FillAsync(FormField field, string answer, CancellationToken cancellationToken) => PageFields.FillAsync(page, field, answer);

    /// <summary>LinkedIn has no file input, so the file goes through the chooser its upload button opens (decision 5).</summary>
    public async Task UploadResumeAsync(ResumeFile resume, CancellationToken cancellationToken)
    {
        var chooser = await page.RunAndWaitForFileChooserAsync(() => FormButtonNamed(LinkedInApplyPages.UploadButtonText).ClickAsync());
        await chooser.SetFilesAsync(new FilePayload { Name = resume.UploadName, MimeType = "application/pdf", Buffer = await File.ReadAllBytesAsync(resume.Path, cancellationToken) });
        var group = LinkedInApplyPages.ResumeGroup;
        await page.Locator($"{group} input[type='radio'][aria-label='{resume.UploadName}']:checked, {group} [role='radio'][aria-label='{resume.UploadName}'] input:checked").First
            .WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = UploadWaitMs });
    }

    public Task WriteCoverLetterAsync(string text, CancellationToken cancellationToken) =>
        throw new ApplyFormException("LeaveNow doesn't write cover letters on LinkedIn.");

    public async Task PressAsync(FormButton button, CancellationToken cancellationToken)
    {
        if (button == FormButton.Close)
        {
            await CloseAsync();
            return;
        }

        if (button == FormButton.FollowCompany)
        {
            await page.Locator(LinkedInApplyPages.Form).Locator(LinkedInApplyPages.FollowCompany).Filter(new() { Has = page.Locator("input[type='checkbox']") }).First.ClickAsync();
            await page.WaitForTimeoutAsync(StepWaitMs);
            return;
        }

        var text = LinkedInApplyPages.ButtonTexts.TryGetValue(button, out var name)
            ? name
            : throw new ApplyFormException($"LinkedIn has no {button} button.");
        await FormButtonNamed(text).ClickAsync();
        if (button == FormButton.Submit)
        {
            await TryWaitForDialogToCloseAsync();
            await TryWaitForConfirmationAsync();
            return;
        }

        await page.WaitForTimeoutAsync(StepWaitMs);
    }

    public Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken) => browser.ScreenshotAsync(cancellationToken);

    private ILocator FormButtonNamed(string text) =>
        page.Locator(LinkedInApplyPages.Form).GetByRole(AriaRole.Button, new() { Name = text, Exact = true }).First;

    /// <summary>
    /// Closing may ask whether to save or discard the application; that prompt hasn't been captured yet, so Discard is
    /// found by its text. An unsent form left open is harmless: the next page load leaves it.
    /// </summary>
    private async Task CloseAsync()
    {
        var close = page.Locator(LinkedInApplyPages.CloseButton).First;
        if (await close.CountAsync() == 0)
        {
            return;
        }

        await close.ClickAsync();
        await page.WaitForTimeoutAsync(StepWaitMs);
        var discard = page.GetByRole(AriaRole.Button, new() { Name = "Discard", Exact = true });
        if (await discard.CountAsync() > 0)
        {
            await discard.First.ClickAsync();
        }
    }

    private async Task TryWaitForDialogToCloseAsync()
    {
        try
        {
            await page.Locator(LinkedInApplyPages.Form).First.WaitForAsync(new() { State = WaitForSelectorState.Detached, Timeout = DialogWaitMs });
        }
        catch (TimeoutException)
        {
        }
    }

    /// <summary>
    /// Returns as soon as "Application submitted" shows, so the screenshot that follows catches it before LinkedIn
    /// swaps it for a loading follow-up dialog.
    /// </summary>
    private async Task TryWaitForConfirmationAsync()
    {
        try
        {
            await page.GetByText("Application submitted", new() { Exact = true }).First.WaitForAsync(new() { Timeout = DialogWaitMs });
        }
        catch (TimeoutException)
        {
        }
    }
}
