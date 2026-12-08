using LeaveNow.Core.Applying;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class JobStreetApplyPagesTests
{
    public static readonly (string Fixture, string Path)[] Job1 =
    [
        ("jobstreet-apply-form-20261204-094926", "/job/96303868/apply"),
        ("jobstreet-apply-form-20261204-094933", "/job/96303868/apply/role-requirements"),
        ("jobstreet-apply-form-20261204-094938", "/job/96303868/apply/profile"),
        ("jobstreet-apply-form-20261204-094943", "/job/96303868/apply/review"),
    ];

    public static readonly (string Fixture, string Path)[] Job2 =
    [
        ("jobstreet-apply-form-20261204-095007", "/job/96303895/apply"),
        ("jobstreet-apply-form-20261204-095015", "/job/96303895/apply/role-requirements"),
        ("jobstreet-apply-form-20261204-095022", "/job/96303895/apply/review"),
    ];

    public static Uri At(string path) => new($"https://my.jobstreet.com{path}?sol=abc");

    public static ApplyPage Read((string Fixture, string Path) step) =>
        JobStreetApplyPages.Parse(SiteFixtures.Read("jobstreet-apply", step.Fixture), At(step.Path));

    [Fact]
    public void Each_step_reads_its_kind_from_the_address_and_its_place_from_the_progress_bar()
    {
        var pages = Job1.Concat(Job2).Select(Read).ToList();

        Assert.Equal(
            [ApplyStepKind.Questions, ApplyStepKind.Questions, ApplyStepKind.Questions, ApplyStepKind.Review, ApplyStepKind.Questions, ApplyStepKind.Questions, ApplyStepKind.Review],
            pages.Select(page => page.Kind));
        Assert.Equal(
            ["Choose documents", "Answer employer questions", "Update Jobstreet Profile", "Review and submit"],
            pages.Take(4).Select(page => page.Signature.Split('|')[1]));
        Assert.Equal(7, pages.Select(page => page.Signature).Distinct().Count());
        Assert.All(pages.Take(3), page => Assert.Equal([FormButton.Next], page.Buttons));
        Assert.Equal([FormButton.Submit], pages[3].Buttons);
    }

    public const string NoneTicked = "aria-checked=\"true\" tabindex=\"0\" data-testid=\"coverLetter-method-none\"";
    public const string NoneUnticked = "aria-checked=\"false\" tabindex=\"0\" data-testid=\"coverLetter-method-none\"";
    public const string WriteUnticked = "aria-checked=\"false\" tabindex=\"-1\" data-testid=\"coverLetter-method-change\"";
    public const string WriteTicked = "aria-checked=\"true\" tabindex=\"-1\" data-testid=\"coverLetter-method-change\"";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_documents_step_is_the_resume_upload_with_the_cover_letter_left_out(int job)
    {
        var page = Read(job == 0 ? Job1[0] : Job2[0]);

        var resume = Assert.Single(page.Step.Fields);
        Assert.Equal((JobStreetApplyPages.ResumeFieldId, FieldKind.File, "[removed]_[removed]_Resume.pdf"), (resume.Id, resume.Kind, resume.Value));
        Assert.Equal(CoverLetterChoice.LeftOut, page.CoverLetter);
        Assert.Empty(page.Corrections);
        Assert.Equal([FormButton.Next], page.Buttons);
    }

    [Fact]
    public void The_documents_step_reads_the_write_your_own_choice_and_an_unticked_one()
    {
        var html = SiteFixtures.Read("jobstreet-apply", Job1[0].Fixture);
        var written = html.Replace(NoneTicked, NoneUnticked).Replace(WriteUnticked, WriteTicked);
        var unticked = html.Replace(NoneTicked, NoneUnticked);

        Assert.Equal(CoverLetterChoice.Written, JobStreetApplyPages.Parse(written, At(Job1[0].Path)).CoverLetter);
        Assert.Equal(CoverLetterChoice.Other, JobStreetApplyPages.Parse(unticked, At(Job1[0].Path)).CoverLetter);
    }

    [Fact]
    public void Steps_after_the_documents_offer_no_cover_letter_choice()
    {
        Assert.All(Job1.Skip(1).Concat(Job2.Skip(1)).Select(Read), page => Assert.Null(page.CoverLetter));
    }

    [Fact]
    public void Role_requirements_give_the_selects_with_their_question_ids_and_options_and_the_database_checkboxes_as_a_multi_select()
    {
        var fields = Read(Job1[1]).Step.Fields;

        Assert.Equal(
            ["question-MY_Q_8094_V_4", "question-MY_Q_9345_V_2", "question-MY_Q_714_V_5", "question-MY_Q_352_V_3", "questionnaire.MY_Q_307_V_3"],
            fields.Select(field => field.Id));
        Assert.All(fields, field => Assert.True(field.Required));
        var rightToWork = fields[0];
        Assert.Equal(("Which of the following statements best describes your right to work in Malaysia?", FieldKind.Select), (rightToWork.Label, rightToWork.Kind));
        Assert.Equal(6, rightToWork.Options.Count);
        Assert.Equal("I'm a Malaysian citizen", rightToWork.Options[0]);
        var databases = fields[4];
        Assert.Equal(("Which of the following Relational Database Management Systems (RDBMS) are you experienced with?", FieldKind.MultiSelect), (databases.Label, databases.Kind));
        Assert.Equal(["MySQL", "Microsoft SQL", "Oracle", "PostgreSQL", "SQLite", "DB2", "Informix", "Sybase", "Teradata", "None of these"], databases.Options);
        Assert.Equal("Microsoft SQL; PostgreSQL", databases.Value);
    }

    [Fact]
    public void The_salary_question_takes_the_jobstreet_buckets()
    {
        var salary = Read(Job2[1]).Step.Fields.Single(field => field.Label == "What's your expected monthly basic salary?");

        Assert.Equal("RM 8K", AnswerResolver.Fit(salary, "8000"));
        Assert.Equal("RM 50K or more", salary.Options[^1]);
    }

    [Fact]
    public void The_profile_steps_info_banner_is_not_an_error()
    {
        var page = Read(Job1[2]);

        Assert.Null(page.Problem);
        Assert.Empty(page.Step.Fields);
    }

    [Fact]
    public void The_review_step_reports_the_answered_count_and_the_attached_resumes_name()
    {
        Assert.Equal(new ReviewFacts("[removed]_[removed]_Resume.pdf", 5, 5), Read(Job1[3]).Review);
        Assert.Equal(new ReviewFacts("[removed]_[removed]_Resume.pdf", 4, 4), Read(Job2[2]).Review);
    }

    [Fact]
    public void A_review_without_the_no_cover_letter_line_includes_a_cover_letter()
    {
        var html = SiteFixtures.Read("jobstreet-apply", Job1[3].Fixture).Replace("data-testid=\"cover-letter-dont\"", "data-testid=\"cover-letter-text\"");

        Assert.True(JobStreetApplyPages.Parse(html, At(Job1[3].Path)).Review!.IncludesCoverLetter);
    }

    [Fact]
    public void A_page_that_leaves_the_apply_steps_without_form_buttons_is_taken_for_success_and_an_apply_step_never_is()
    {
        Assert.Equal(ApplyStepKind.Success, JobStreetApplyPages.Parse("<html><body><h1>Application sent</h1></body></html>", At("/job/96303868/apply/success")).Kind);
        Assert.Equal(ApplyStepKind.Unrecognised, JobStreetApplyPages.Parse("<html><body><h1>Search</h1></body></html>", At("/jobs")).Kind);
        Assert.Equal(ApplyStepKind.Review, JobStreetApplyPages.Parse("<html><body></body></html>", At("/job/96303868/apply/review")).Kind);
    }
}
