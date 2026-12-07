using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Browser;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>JobStreet's apply pages. <see cref="JobStreetApplyPages"/> reads them; this presses, fills and uploads.</summary>
public sealed class JobStreetApplyForm(IBrowserSession browser, IPage page) : IApplyForm
{
    private const float StepWaitMs = 2000;
    private const float UploadWaitMs = 60000;

    public static async Task<JobStreetApplyForm> OpenAsync(IBrowserSession browser, JobPosting job, CancellationToken cancellationToken)
    {
        var listing = SitePages.OnSite(JobSource.JobStreet, job.Url);
        var loaded = await browser.LoadPageAsync(new Uri(listing.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/apply"), cancellationToken);
        JobStreetPages.ThrowIfBlocked(HtmlText.Parse(loaded.Html), loaded.Url);
        return new JobStreetApplyForm(browser, await browser.PageAsync());
    }

    public async Task<ApplyPage> ReadAsync(CancellationToken cancellationToken)
    {
        var read = JobStreetApplyPages.Parse(await page.ContentAsync(), new Uri(page.Url));
        return read with { Step = await PageFields.WithLiveValuesAsync(page, read.Step) };
    }

    public Task FillAsync(FormField field, string answer, CancellationToken cancellationToken) => PageFields.FillAsync(page, field, answer);

    public async Task UploadResumeAsync(ResumeFile resume, CancellationToken cancellationToken)
    {
        await page.Locator(JobStreetApplyPages.ResumeInput).SetInputFilesAsync(
            new FilePayload { Name = resume.UploadName, MimeType = "application/pdf", Buffer = await File.ReadAllBytesAsync(resume.Path, cancellationToken) });
        await page.WaitForFunctionAsync(
            """
            ([selector, name]) => [...document.querySelectorAll(selector)].some(radio => radio.checked
              && (document.querySelector('label[for="' + CSS.escape(radio.id) + '"]')?.textContent ?? '').replace(/\s+/g, ' ').trim() === name)
            """,
            new object[] { JobStreetApplyPages.ResumeChoices, resume.UploadName },
            new() { Timeout = UploadWaitMs });
    }

    /// <summary>Closing does nothing: nothing is sent before Submit, and the next page load leaves the form.</summary>
    public async Task PressAsync(FormButton button, CancellationToken cancellationToken)
    {
        if (button == FormButton.Close)
        {
            return;
        }

        var testId = JobStreetApplyPages.ButtonTestIds.TryGetValue(button, out var id)
            ? id
            : throw new ApplyFormException($"JobStreet has no {button} button.");
        var control = page.Locator($"[data-testid='{testId}']").First;
        if (button == FormButton.NoCoverLetter)
        {
            await page.Locator($"label[for='{await control.GetAttributeAsync("id")}']").First.ClickAsync();
        }
        else
        {
            await control.ClickAsync();
        }

        await page.WaitForTimeoutAsync(StepWaitMs);
    }

    public Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken) => browser.ScreenshotAsync(cancellationToken);
}
