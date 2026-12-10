using System.Text.RegularExpressions;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class LinkedInApplyPagesTests
{
    private static readonly Uri JobPage = new("https://www.linkedin.com/jobs/view/4492572350/");

    public const string Job1Contact = "linkedin-apply-form-20261204-094453";
    public const string Job1Resume = "linkedin-apply-form-20261204-094502";
    public const string Job1ResumeAgain = "linkedin-apply-form-20261204-094508";
    public const string Job1Questions = "linkedin-apply-form-20261204-094520";
    public const string Job1Review = "linkedin-apply-form-20261204-094525";
    public const string Job1Submitted = "linkedin-apply-form-20261204-094530";
    public const string Job2Contact = "linkedin-apply-form-20261204-094737";
    public const string Job2Resume = "linkedin-apply-form-20261204-094740";
    public const string Job2WorkExperience = "linkedin-apply-form-20261204-094746";
    public const string Job2Education = "linkedin-apply-form-20261204-094750";
    public const string Job2Questions = "linkedin-apply-form-20261204-094823";
    public const string Job2Review = "linkedin-apply-form-20261204-094828";

    // Captured on 2026-12-10, after LinkedIn removed every data-view-name.
    public const string Job3Contact = "linkedin-apply-form-20261210-022540";
    public const string Job3Resume = "linkedin-apply-form-20261210-022601";
    public const string Job3Questions = "linkedin-apply-form-20261210-022628";
    public const string Job3Review = "linkedin-apply-form-20261210-022644";

    public static readonly TheoryData<string> CapturedUntil20261208 =
    [
        Job1Contact, Job1Resume, Job1ResumeAgain, Job1Questions, Job1Review, Job1Submitted,
        Job2Contact, Job2Resume, Job2WorkExperience, Job2Education, Job2Questions, Job2Review,
    ];

    public static ApplyPage Read(string fixture) => LinkedInApplyPages.Parse(SiteFixtures.Read("linkedin-apply", fixture), JobPage);

    public static string OnePageForm() =>
        SiteFixtures.Read("linkedin-apply", Job1Resume).Replace(">Next</span>", ">Submit application</span>", StringComparison.Ordinal);

    private static string WithoutViewNames(string html) => Regex.Replace(html, "\\sdata-view-name=\"[^\"]*\"", "");

    private static object Facts(ApplyPage page) => new
    {
        page.Kind,
        page.Signature,
        Buttons = string.Join(",", page.Buttons.Order()),
        Corrections = string.Join(",", page.Corrections),
        page.Review,
        page.Problem,
        Fields = string.Join("\n", page.Step.Fields.Select(f => $"{f.Id}|{f.Label}|{f.Kind}|{f.Required}|{f.Value}|{string.Join(";", f.Options)}")),
    };

    [Fact]
    public void A_one_page_form_with_the_resume_and_submit_reads_as_review_and_keeps_its_resume_field()
    {
        var page = LinkedInApplyPages.Parse(OnePageForm(), JobPage);

        Assert.Equal(ApplyStepKind.Review, page.Kind);
        Assert.Contains(FormButton.Submit, page.Buttons);
        var field = Assert.Single(page.Step.Fields);
        Assert.Equal(LinkedInApplyPages.ResumeFieldId, field.Id);
        Assert.Equal(new ReviewFacts(field.Value), page.Review);
    }

    [Theory]
    [InlineData(Job1Contact, ApplyStepKind.Questions)]
    [InlineData(Job1Resume, ApplyStepKind.Questions)]
    [InlineData(Job1ResumeAgain, ApplyStepKind.Questions)]
    [InlineData(Job1Questions, ApplyStepKind.Questions)]
    [InlineData(Job1Review, ApplyStepKind.Review)]
    [InlineData(Job1Submitted, ApplyStepKind.Success)]
    [InlineData(Job2Contact, ApplyStepKind.Questions)]
    [InlineData(Job2Resume, ApplyStepKind.Questions)]
    [InlineData(Job2WorkExperience, ApplyStepKind.Questions)]
    [InlineData(Job2Education, ApplyStepKind.Questions)]
    [InlineData(Job2Questions, ApplyStepKind.Questions)]
    [InlineData(Job2Review, ApplyStepKind.Review)]
    [InlineData(Job3Contact, ApplyStepKind.Questions)]
    [InlineData(Job3Resume, ApplyStepKind.Questions)]
    [InlineData(Job3Questions, ApplyStepKind.Questions)]
    [InlineData(Job3Review, ApplyStepKind.Review)]
    public void Each_captured_step_reads_as_its_kind(string fixture, ApplyStepKind kind)
    {
        var page = Read(fixture);

        Assert.Equal(kind, page.Kind);
        Assert.Null(page.Problem);
    }

    [Fact]
    public void Job_1_step_1_gives_the_email_select_the_country_code_select_and_the_prefilled_mobile_number_all_required()
    {
        var page = Read(Job1Contact);

        Assert.Equal(
            [("Email address", FieldKind.Select, true), ("Phone country code", FieldKind.Select, true), ("Mobile phone number", FieldKind.Text, true)],
            page.Step.Fields.Select(field => (field.Label, field.Kind, field.Required)));
        Assert.Equal(2, page.Step.Fields[0].Options.Count);
        Assert.Contains("Malaysia (+60)", page.Step.Fields[1].Options);
        Assert.Equal("[removed]", page.Step.Fields[2].Value);
        Assert.Equal([FormButton.Next], page.Buttons);
        Assert.StartsWith("1/4 pages|", page.Signature);
    }

    [Fact]
    public void The_resume_step_is_one_upload_field_holding_the_chosen_file_and_its_earlier_uploads_are_not_a_question()
    {
        var field = Assert.Single(Read(Job1Resume).Step.Fields);

        Assert.Equal((LinkedInApplyPages.ResumeFieldId, FieldKind.File, true, "[removed]_[removed]_Resume.pdf"), (field.Id, field.Kind, field.Required, field.Value));
    }

    [Fact]
    public void Job_1_step_3_gives_three_required_text_questions_and_two_yes_or_no_radios_with_their_question_text()
    {
        var page = Read(Job1Questions);

        Assert.Equal(
            [
                ("How many years of work experience do you have with Laravel?", FieldKind.Text, true),
                ("How many years of work experience do you have with HTML5?", FieldKind.Text, true),
                ("How many years of work experience do you have with Cascading Style Sheets (CSS)?", FieldKind.Text, true),
                ("Are you comfortable commuting to this job's location?", FieldKind.Radio, true),
                ("Are you comfortable working in an onsite setting?", FieldKind.Radio, true),
            ],
            page.Step.Fields.Select(field => (field.Label, field.Kind, field.Required)));
        var commute = page.Step.Fields[3];
        Assert.Equal(["Yes", "No"], commute.Options);
        Assert.Equal("Yes", commute.Value);
        Assert.StartsWith("radio-group-", commute.Id);
        Assert.Equal([FormButton.Review], page.Buttons);
    }

    [Fact]
    public void A_radio_keeps_the_option_spelled_as_the_site_shows_it()
    {
        var notice = Read(Job2Questions).Step.Fields.Single(field => field.Label == "Notice Period");

        Assert.Equal(["0-15 Days", "1 Month", "2 Months", ">2 Months"], notice.Options);
        Assert.Equal(">2 Months", notice.Value);
    }

    [Theory]
    [InlineData(Job2WorkExperience)]
    [InlineData(Job2Education)]
    public void The_workable_forms_work_experience_and_education_steps_have_no_fields(string fixture)
    {
        var page = Read(fixture);

        Assert.Empty(page.Step.Fields);
        Assert.Equal([FormButton.Next], page.Buttons);
    }

    [Fact]
    public void The_review_step_has_submit_the_ticked_follow_checkbox_to_untick_and_the_attached_resume()
    {
        var page = Read(Job1Review);

        Assert.Equal([FormButton.Submit], page.Buttons);
        Assert.Equal([FormButton.FollowCompany], page.Corrections);
        Assert.Equal(new ReviewFacts("[removed]_[removed]_Resume.pdf"), page.Review);
        Assert.Empty(page.Step.Fields);
    }

    [Fact]
    public void A_review_resume_card_without_a_preview_link_still_names_the_file()
    {
        // As seen on 2026-12-05: the card shows the file name with no preview link after it.
        var html = Regex.Replace(SiteFixtures.Read("linkedin-apply", Job1Review), "<a [^>]*/ambry/[^>]*>.*?</a>", "");

        var page = LinkedInApplyPages.Parse(html, JobPage);

        Assert.Equal("[removed]_[removed]_Resume.pdf", page.Review?.AttachedResume);
    }

    [Fact]
    public void The_page_after_submit_reads_as_success_and_the_open_form_does_not()
    {
        Assert.Equal(ApplyStepKind.Success, Read(Job1Submitted).Kind);
        Assert.All([Job1Contact, Job1Review, Job2Review], fixture => Assert.NotEqual(ApplyStepKind.Success, Read(fixture).Kind));
    }

    [Theory]
    [InlineData("<button type=\"button\" aria-label=\"Easy Apply to this job\"><span>Easy Apply</span></button>")]
    [InlineData("<a href=\"https://www.linkedin.com/safety/go/?url=x\" target=\"_blank\" aria-label=\"Apply on company website\">Apply</a>")]
    public void Both_apply_buttons_are_found_as_linkedin_draws_them_now(string button)
    {
        var page = HtmlText.Parse($"<main><div>{button}</div><p>Save</p></main>");

        Assert.NotNull(page.QuerySelector(LinkedInApplyPages.ApplyButton));
    }

    [Fact]
    public void A_job_still_showing_easy_apply_is_not_read_as_submitted()
    {
        var html = "<main><button type=\"button\" aria-label=\"Easy Apply to this job\">Easy Apply</button><p>Application submitted</p></main>";

        Assert.NotEqual(ApplyStepKind.Success, LinkedInApplyPages.Parse(html, JobPage).Kind);
    }

    [Fact]
    public void The_2026_12_10_contact_step_gives_the_two_selects_and_the_mobile_number_and_next()
    {
        var page = Read(Job3Contact);

        Assert.Equal(
            [("Email address", FieldKind.Select, true), ("Phone country code", FieldKind.Select, true), ("Mobile phone number", FieldKind.Text, true)],
            page.Step.Fields.Select(field => (field.Label, field.Kind, field.Required)));
        Assert.Contains("Malaysia (+60)", page.Step.Fields[1].Options);
        Assert.Equal([FormButton.Next], page.Buttons);
        Assert.StartsWith("1/4 pages|", page.Signature);
    }

    [Fact]
    public void The_2026_12_10_resume_step_is_one_upload_field_holding_the_ticked_file()
    {
        var page = Read(Job3Resume);

        var field = Assert.Single(page.Step.Fields);
        Assert.Equal((LinkedInApplyPages.ResumeFieldId, FieldKind.File, true, "[removed]_[removed]_Resume.pdf"), (field.Id, field.Kind, field.Required, field.Value));
        Assert.Equal([FormButton.Next], page.Buttons);
    }

    [Fact]
    public void The_2026_12_10_questions_step_gives_six_required_text_questions_and_review()
    {
        var page = Read(Job3Questions);

        Assert.Equal(6, page.Step.Fields.Count);
        Assert.All(page.Step.Fields, field => Assert.Equal((FieldKind.Text, true), (field.Kind, field.Required)));
        Assert.Equal("How many years of work experience do you have with Microsoft SQL Server?", page.Step.Fields[0].Label);
        Assert.Equal("2", page.Step.Fields[0].Value);
        Assert.Equal([FormButton.Review], page.Buttons);
    }

    [Fact]
    public void The_2026_12_10_review_step_has_submit_and_the_attached_resume_and_nothing_to_untick()
    {
        var page = Read(Job3Review);

        Assert.Equal([FormButton.Submit], page.Buttons);
        Assert.Empty(page.Corrections);
        Assert.Equal(new ReviewFacts("[removed]_[removed]_Resume.pdf"), page.Review);
        Assert.Empty(page.Step.Fields);
    }

    [Theory]
    [MemberData(nameof(CapturedUntil20261208))]
    public void Older_steps_read_the_same_without_their_view_names(string fixture)
    {
        var html = SiteFixtures.Read("linkedin-apply", fixture);
        var stripped = WithoutViewNames(html);
        Assert.DoesNotContain("data-view-name=", stripped);

        Assert.Equal(Facts(LinkedInApplyPages.Parse(html, JobPage)), Facts(LinkedInApplyPages.Parse(stripped, JobPage)));
    }

    [Theory]
    [InlineData(Job1Questions)]
    [InlineData(Job2Questions)]
    [InlineData(Job1Review)]
    public void Radios_and_the_follow_checkbox_read_the_same_without_their_roles(string fixture)
    {
        // Resume radios lost role="radio" and aria-checked on 2026-12-08; question radios may have too.
        var html = SiteFixtures.Read("linkedin-apply", fixture);
        var bare = Regex.Replace(WithoutViewNames(html), "\\s(role=\"(radio|checkbox)\"|aria-checked=\"[^\"]*\")", "");

        Assert.Equal(Facts(LinkedInApplyPages.Parse(html, JobPage)), Facts(LinkedInApplyPages.Parse(bare, JobPage)));
    }

    [Fact]
    public void A_radio_question_is_required_with_a_space_before_its_star()
    {
        // Seen on 2026-12-10: "Willing to work onsite opportunity *". Read as optional, such radios were left blank.
        var html = SiteFixtures.Read("linkedin-apply", Job1Questions).Replace("location?*<", "location? *<").Replace("onsite setting?*<", "onsite setting?  *<");

        var radios = LinkedInApplyPages.Parse(html, JobPage).Step.Fields.Where(field => field.Kind == FieldKind.Radio).ToList();

        Assert.Equal(
            ["Are you comfortable commuting to this job's location?", "Are you comfortable working in an onsite setting?"],
            radios.Select(field => field.Label));
        Assert.All(radios, field => Assert.True(field.Required));
    }

    [Fact]
    public void Steps_have_different_signatures_so_an_unchanged_step_shows()
    {
        var signatures = new[] { Job1Contact, Job1Resume, Job1Questions, Job1Review }.Select(fixture => Read(fixture).Signature);

        Assert.Equal(4, signatures.Distinct().Count());
        Assert.Equal(Read(Job1Resume).Signature, Read(Job1ResumeAgain).Signature);
    }

    [Fact]
    public void A_job_page_without_the_form_or_a_submitted_application_is_unrecognised()
    {
        var html = SiteFixtures.Read("linkedin", "linkedin-job-details-20261201-094839");

        Assert.Equal(ApplyStepKind.Unrecognised, LinkedInApplyPages.Parse(html, JobPage).Kind);
    }

    [Fact]
    public void A_field_marked_invalid_is_the_steps_problem()
    {
        var html = SiteFixtures.Read("linkedin-apply", Job1Questions).Replace("aria-label=\"How many years of work experience do you have with Laravel?\"", "aria-invalid=\"true\" aria-label=\"How many years of work experience do you have with Laravel?\"");

        Assert.Equal("\"How many years of work experience do you have with Laravel?\" is marked invalid", LinkedInApplyPages.Parse(html, JobPage).Problem);
    }

    [Fact]
    public void The_login_wall_is_logged_out()
    {
        var problem = Assert.Throws<SiteProblemException>(() => LinkedInApplyPages.Parse("<html><body></body></html>", new Uri("https://www.linkedin.com/authwall")));

        Assert.Equal(SiteProblem.LoggedOut, problem.Problem);
    }
}
