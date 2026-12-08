using LeaveNow.Core.Applying;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public sealed class ApplyFormRunnerTests : IDisposable
{
    private const string Laravel = "How many years of work experience do you have with Laravel?";
    private const string Commute = "Are you comfortable commuting to this job's location?";
    private const string RightToWork = "Which of the following statements best describes your right to work in Malaysia?";
    private const string Databases = "Which of the following Relational Database Management Systems (RDBMS) are you experienced with?";
    private const string AssumedJobStreetSuccessHtml = "<html><body><h1>Application sent</h1></body></html>";

    private readonly string _pdf = Path.Combine(Path.GetTempPath(), $"leavenow-runner-{Guid.NewGuid():N}.pdf");
    private readonly ResumeFile _resume;

    public ApplyFormRunnerTests()
    {
        File.WriteAllBytes(_pdf, [0x25, 0x50, 0x44, 0x46]);
        _resume = ResumeFile.For(_pdf, "Aisha binti Rahman");
    }

    public void Dispose() => File.Delete(_pdf);

    public enum Site
    {
        LinkedIn,
        JobStreet,
    }

    private static FakeApplyForm Form(Site site, bool withSuccess = true, int? stuckAt = null, string? reviewShows = null, Exception? submitThrows = null)
    {
        if (site == Site.LinkedIn)
        {
            var url = new Uri("https://www.linkedin.com/jobs/view/4492572350/");
            string[] fixtures = [LinkedInApplyPagesTests.Job1Contact, LinkedInApplyPagesTests.Job1Resume, LinkedInApplyPagesTests.Job1Questions, LinkedInApplyPagesTests.Job1Review];
            var steps = fixtures.Select(fixture => (SiteFixtures.Read("linkedin-apply", fixture), url)).ToList();
            if (withSuccess)
            {
                steps.Add((SiteFixtures.Read("linkedin-apply", LinkedInApplyPagesTests.Job1Submitted), url));
            }

            var form = new FakeApplyForm(LinkedInApplyPages.Parse, steps) { StuckAt = stuckAt, ReviewShowsResume = reviewShows, SubmitThrows = submitThrows };
            // LinkedIn preselects the account's email and the country code; the select's choice isn't in the HTML.
            form.Live["Email address"] = "[removed]";
            form.Live["Phone country code"] = "Malaysia (+60)";
            form.Live[Laravel] = null;
            form.Live[Commute] = null;
            return form;
        }

        var jobStreet = JobStreetApplyPagesTests.Job1
            .Select(step => (SiteFixtures.Read("jobstreet-apply", step.Fixture), JobStreetApplyPagesTests.At(step.Path)))
            .ToList();
        if (withSuccess)
        {
            jobStreet.Add((AssumedJobStreetSuccessHtml, JobStreetApplyPagesTests.At("/job/96303868/apply/success")));
        }

        var jobStreetForm = new FakeApplyForm(JobStreetApplyPages.Parse, jobStreet) { StuckAt = stuckAt, ReviewShowsResume = reviewShows, SubmitThrows = submitThrows };
        jobStreetForm.Live[Databases] = null;
        return jobStreetForm;
    }

    private AnswerResolver Answers(bool knowsEverything = true)
    {
        var bank = new List<AnswerBankEntry>
        {
            Entry(1, Commute, "Yes"),
            Entry(2, RightToWork, "I'm a Malaysian citizen"),
            Entry(3, "Which of the following types of qualifications do you have?", "Bachelor's degree"),
            Entry(4, "How many years' experience do you have as a software engineer?", "4"),
            Entry(5, "How many years' experience do you have using SQL queries?", "4"),
            Entry(6, Databases, "PostgreSQL; Microsoft SQL"),
        };
        if (knowsEverything)
        {
            bank.Add(Entry(7, Laravel, "2"));
        }
        else
        {
            bank.RemoveAll(entry => entry.Id == 2);
        }

        var profile = new ProfileData { Contact = new ContactInfo { FullName = "Aisha binti Rahman", Email = "aisha@example.com", Phone = "+60 12-345 6789" } };
        return new AnswerResolver(new ApplicantFacts(profile, new JobPreferences { ExpectedMonthlySalary = 8000 }, bank, _pdf));
    }

    private static AnswerBankEntry Entry(int id, string question, string answer)
    {
        var entry = new AnswerBankEntry { Id = id, Answer = answer };
        entry.SetQuestion(question);
        return entry;
    }

    private readonly List<List<FormButton>> _pressedWhenSubmitRecorded = [];

    private Task<ApplyResult> RunAsync(FakeApplyForm form, bool dryRun, bool knowsEverything = true, string? coverLetter = null) =>
        ApplyFormRunner.RunAsync(
            form,
            Answers(knowsEverything),
            _resume with { CoverLetter = coverLetter },
            dryRun,
            _ =>
            {
                _pressedWhenSubmitRecorded.Add([.. form.Pressed]);
                return Task.CompletedTask;
            },
            CancellationToken.None);

    [Fact]
    public async Task A_full_linkedin_form_in_dry_run_fills_every_step_unticks_follow_and_stops_on_review_with_a_screenshot()
    {
        var form = Form(Site.LinkedIn);

        var result = await RunAsync(form, dryRun: true);

        Assert.IsType<ApplyResult.StoppedBeforeSubmit>(result);
        Assert.Equal([(Laravel, "2"), (Commute, "Yes")], form.Filled);
        Assert.Equal(["Aisha_Rahman_Resume.pdf"], form.Uploads);
        Assert.Equal([FormButton.Next, FormButton.Next, FormButton.Review, FormButton.FollowCompany, FormButton.Close], form.Pressed);
    }

    [Fact]
    public async Task A_one_page_linkedin_form_uploads_the_tailored_resume_before_it_submits()
    {
        var url = new Uri("https://www.linkedin.com/jobs/view/4492572350/");
        var form = new FakeApplyForm(LinkedInApplyPages.Parse,
        [
            (LinkedInApplyPagesTests.OnePageForm(), url),
            (SiteFixtures.Read("linkedin-apply", LinkedInApplyPagesTests.Job1Submitted), url),
        ]);

        var result = await RunAsync(form, dryRun: false);

        Assert.IsType<ApplyResult.Submitted>(result);
        Assert.Equal(["Aisha_Rahman_Resume.pdf"], form.Uploads);
        Assert.Equal([FormButton.Submit], form.Pressed);
    }

    [Fact]
    public async Task The_workable_form_passes_its_steps_without_fields_and_keeps_prefilled_answers()
    {
        var url = new Uri("https://www.linkedin.com/jobs/view/4459118562/");
        string[] fixtures =
        [
            LinkedInApplyPagesTests.Job2Contact, LinkedInApplyPagesTests.Job2Resume, LinkedInApplyPagesTests.Job2WorkExperience,
            LinkedInApplyPagesTests.Job2Education, LinkedInApplyPagesTests.Job2Questions, LinkedInApplyPagesTests.Job2Review,
        ];
        var form = new FakeApplyForm(LinkedInApplyPages.Parse, fixtures.Select(fixture => (SiteFixtures.Read("linkedin-apply", fixture), url)).ToList());
        form.Live["Email address"] = "[removed]";
        form.Live["Phone country code"] = "Malaysia (+60)";

        var result = await RunAsync(form, dryRun: true);

        Assert.IsType<ApplyResult.StoppedBeforeSubmit>(result);
        Assert.Empty(form.Filled);
        Assert.Equal([FormButton.Next, FormButton.Next, FormButton.Next, FormButton.Next, FormButton.Review, FormButton.Close], form.Pressed);
    }

    [Fact]
    public async Task A_full_jobstreet_form_in_dry_run_fills_the_questions_and_stops_on_review()
    {
        var form = Form(Site.JobStreet);

        var result = await RunAsync(form, dryRun: true);

        Assert.IsType<ApplyResult.StoppedBeforeSubmit>(result);
        Assert.Equal(
            [
                (RightToWork, "I'm a Malaysian citizen"),
                ("Which of the following types of qualifications do you have?", "Bachelor's Degree"),
                ("How many years' experience do you have as a software engineer?", "4 years"),
                ("How many years' experience do you have using SQL queries?", "4 years"),
                (Databases, "Microsoft SQL; PostgreSQL"),
            ],
            form.Filled);
        Assert.Equal(["Aisha_Rahman_Resume.pdf"], form.Uploads);
        Assert.Equal([FormButton.Next, FormButton.Next, FormButton.Next, FormButton.Close], form.Pressed);
    }

    [Theory]
    [InlineData(Site.LinkedIn)]
    [InlineData(Site.JobStreet)]
    public async Task With_dry_run_off_submit_is_pressed_once_and_the_success_page_means_submitted(Site site)
    {
        var form = Form(site);

        var result = await RunAsync(form, dryRun: false);

        Assert.IsType<ApplyResult.Submitted>(result);
        Assert.Single(form.Pressed, FormButton.Submit);
        Assert.Equal(FormButton.Submit, form.Pressed[^1]);
        Assert.Equal(form.Pressed[..^1], Assert.Single(_pressedWhenSubmitRecorded));
    }

    [Theory]
    [InlineData(Site.LinkedIn)]
    [InlineData(Site.JobStreet)]
    public async Task A_submit_that_throws_was_still_recorded_before_the_press(Site site)
    {
        var form = Form(site, submitThrows: new TimeoutException("Timeout 30000ms exceeded."));

        await RunAsync(form, dryRun: false);

        Assert.DoesNotContain(FormButton.Submit, Assert.Single(_pressedWhenSubmitRecorded));
        Assert.Single(form.Pressed, FormButton.Submit);
    }

    [Theory]
    [InlineData(Site.LinkedIn, true, true)]
    [InlineData(Site.JobStreet, true, true)]
    [InlineData(Site.LinkedIn, false, false)]
    [InlineData(Site.JobStreet, false, false)]
    public async Task A_form_that_stops_before_submit_never_records_a_submit(Site site, bool dryRun, bool knowsEverything)
    {
        var form = Form(site);

        await RunAsync(form, dryRun, knowsEverything);

        Assert.Empty(_pressedWhenSubmitRecorded);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
    }

    [Fact]
    public async Task A_hook_that_throws_leaves_submit_unpressed()
    {
        var form = Form(Site.JobStreet);

        await Assert.ThrowsAsync<IOException>(() => ApplyFormRunner.RunAsync(
            form, Answers(), _resume, dryRun: false, _ => throw new IOException("database down"), CancellationToken.None));

        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
    }

    [Theory]
    [InlineData(Site.LinkedIn, Laravel)]
    [InlineData(Site.JobStreet, RightToWork)]
    public async Task An_unknown_required_question_closes_the_form_unsubmitted_and_asks_it(Site site, string question)
    {
        var form = Form(site);

        var result = await RunAsync(form, dryRun: false, knowsEverything: false);

        Assert.Equal(question, Assert.Single(Assert.IsType<ApplyResult.NeedsAnswers>(result).Fields).Label);
        Assert.Equal(FormButton.Close, form.Pressed[^1]);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
    }

    [Theory]
    [InlineData(Site.LinkedIn, 2)]
    [InlineData(Site.JobStreet, 1)]
    public async Task A_step_that_does_not_change_after_next_fails_unsubmitted(Site site, int stuckAt)
    {
        var form = Form(site, stuckAt: stuckAt);

        var failure = await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false));

        Assert.Contains("stayed on the same step", failure.Message);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
        Assert.Empty(_pressedWhenSubmitRecorded);
    }

    [Theory]
    [InlineData(Site.LinkedIn)]
    [InlineData(Site.JobStreet)]
    public async Task A_review_showing_a_different_resume_fails_unsubmitted(Site site)
    {
        var form = Form(site, reviewShows: "Aisha_Rahman_Resume_old.pdf");

        var failure = await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false));

        Assert.Contains("Aisha_Rahman_Resume_old.pdf", failure.Message);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
        Assert.Empty(_pressedWhenSubmitRecorded);
    }

    [Theory]
    [InlineData(Site.LinkedIn)]
    [InlineData(Site.JobStreet)]
    public async Task A_submit_with_no_success_state_is_unconfirmed_with_a_screenshot_and_submit_was_pressed_once(Site site)
    {
        var form = Form(site, withSuccess: false);

        var result = await RunAsync(form, dryRun: false);

        var unconfirmed = Assert.IsType<ApplyResult.Unconfirmed>(result);
        Assert.Equal("After Submit the page was still the review step.", unconfirmed.Reason);
        Assert.NotNull(unconfirmed.Screenshot);
        Assert.Single(form.Pressed, FormButton.Submit);
    }

    [Theory]
    [InlineData(Site.LinkedIn)]
    [InlineData(Site.JobStreet)]
    public async Task A_submit_that_throws_is_unconfirmed_not_failed(Site site)
    {
        var form = Form(site, submitThrows: new TimeoutException("Timeout 30000ms exceeded."));

        var result = await RunAsync(form, dryRun: false);

        Assert.Equal("Submit was pressed and then: Timeout 30000ms exceeded.", Assert.IsType<ApplyResult.Unconfirmed>(result).Reason);
    }

    [Fact]
    public async Task A_jobstreet_review_with_unanswered_questions_fails_unsubmitted()
    {
        var steps = JobStreetApplyPagesTests.Job1
            .Select(step => (SiteFixtures.Read("jobstreet-apply", step.Fixture).Replace("> 5 out of 5 <", "> 4 out of 5 <"), JobStreetApplyPagesTests.At(step.Path)))
            .ToList();
        var form = new FakeApplyForm(JobStreetApplyPages.Parse, steps);

        var failure = await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false));

        Assert.Equal("The review shows 4 of 5 questions answered.", failure.Message);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
    }

    private const string Letter = "Dear Hiring Manager,\n\nI would like to apply.\n\nSincerely,\nAisha binti Rahman";

    private static FakeApplyForm JobStreetForm(Func<string, string>? editDocuments = null, bool? reviewShowsCoverLetter = null)
    {
        var steps = JobStreetApplyPagesTests.Job1
            .Select((step, index) =>
            {
                var html = SiteFixtures.Read("jobstreet-apply", step.Fixture);
                return (index == 0 && editDocuments is not null ? editDocuments(html) : html, JobStreetApplyPagesTests.At(step.Path));
            })
            .Append((AssumedJobStreetSuccessHtml, JobStreetApplyPagesTests.At("/job/96303868/apply/success")))
            .ToList();
        var form = new FakeApplyForm(JobStreetApplyPages.Parse, steps) { ReviewShowsCoverLetter = reviewShowsCoverLetter };
        form.Live[Databases] = null;
        return form;
    }

    [Fact]
    public async Task A_jobstreet_application_with_a_cover_letter_chooses_write_your_own_types_it_and_submits()
    {
        var form = JobStreetForm();

        var result = await RunAsync(form, dryRun: false, coverLetter: Letter);

        Assert.IsType<ApplyResult.Submitted>(result);
        Assert.Equal([Letter], form.CoverLetters);
        Assert.Equal([FormButton.WriteCoverLetter, FormButton.Next, FormButton.Next, FormButton.Next, FormButton.Submit], form.Pressed);
    }

    [Fact]
    public async Task A_jobstreet_application_without_a_cover_letter_leaves_it_out_and_writes_nothing()
    {
        var form = JobStreetForm();

        await RunAsync(form, dryRun: false);

        Assert.Empty(form.CoverLetters);
        Assert.DoesNotContain(FormButton.WriteCoverLetter, form.Pressed);
        Assert.DoesNotContain(FormButton.NoCoverLetter, form.Pressed);
    }

    [Fact]
    public async Task A_jobstreet_cover_letter_choice_other_than_none_is_set_back_to_none_without_a_letter()
    {
        var form = JobStreetForm(html => html.Replace(JobStreetApplyPagesTests.NoneTicked, JobStreetApplyPagesTests.NoneUnticked));

        var result = await RunAsync(form, dryRun: false);

        Assert.IsType<ApplyResult.Submitted>(result);
        Assert.Equal(FormButton.NoCoverLetter, form.Pressed[0]);
    }

    [Fact]
    public async Task A_review_without_the_written_cover_letter_fails_unsubmitted()
    {
        var form = JobStreetForm(reviewShowsCoverLetter: false);

        var failure = await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false, coverLetter: Letter));

        Assert.Equal("The review shows no cover letter, but LeaveNow wrote one.", failure.Message);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
        Assert.Empty(_pressedWhenSubmitRecorded);
    }

    [Fact]
    public async Task A_review_with_a_cover_letter_nobody_wrote_fails_unsubmitted()
    {
        var form = JobStreetForm(reviewShowsCoverLetter: true);

        var failure = await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false));

        Assert.Equal("The review includes a cover letter LeaveNow didn't write.", failure.Message);
        Assert.DoesNotContain(FormButton.Submit, form.Pressed);
    }

    [Fact]
    public async Task A_linkedin_application_with_a_cover_letter_is_unchanged()
    {
        var form = Form(Site.LinkedIn);

        var result = await RunAsync(form, dryRun: false, coverLetter: Letter);

        Assert.IsType<ApplyResult.Submitted>(result);
        Assert.Empty(form.CoverLetters);
    }

    [Fact]
    public async Task A_resume_over_two_megabytes_is_never_uploaded()
    {
        await File.WriteAllBytesAsync(_pdf, new byte[ResumeFile.MaxBytes + 1]);
        var form = Form(Site.LinkedIn);

        await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: true));

        Assert.Empty(form.Uploads);
    }

    [Fact]
    public async Task The_page_after_submit_before_any_submit_is_a_failure()
    {
        var url = new Uri("https://www.linkedin.com/jobs/view/4492572350/");
        var form = new FakeApplyForm(LinkedInApplyPages.Parse, [(SiteFixtures.Read("linkedin-apply", LinkedInApplyPagesTests.Job1Submitted), url)]);

        await Assert.ThrowsAsync<ApplyFormException>(() => RunAsync(form, dryRun: false));

        Assert.Empty(form.Pressed);
    }
}
