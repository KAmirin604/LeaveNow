using System.Text.RegularExpressions;
using AngleSharp.Dom;
using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// JobStreet's apply pages (milestone 6b appendix): <c>/job/{id}/apply</c> for documents, then
/// <c>/apply/role-requirements</c>, <c>/apply/profile</c> when shown, and <c>/apply/review</c>. The step comes from the
/// address; fields come from <c>questionnaire.{QID}</c> names, <c>label[for]</c> and <c>data-testid</c>.
/// </summary>
public static partial class JobStreetApplyPages
{
    public const string ResumeFieldId = "resume";
    public const string ResumeInput = "#resume-fileFile";
    public const string ResumeChoices = "[data-testid='resumeSelectInput'] input[type='radio']";
    public const string CoverLetterText = "[data-testid='coverLetterTextInput']";

    public static readonly IReadOnlyDictionary<FormButton, string> ButtonTestIds = new Dictionary<FormButton, string>
    {
        [FormButton.Next] = "continue-button",
        [FormButton.Submit] = "review-submit-application",
        [FormButton.NoCoverLetter] = "coverLetter-method-none",
        [FormButton.WriteCoverLetter] = "coverLetter-method-change",
    };

    /// <summary>The cover letter radios, which are pressed through their labels.</summary>
    public static readonly IReadOnlySet<FormButton> CoverLetterButtons = new HashSet<FormButton> { FormButton.NoCoverLetter, FormButton.WriteCoverLetter };

    private enum Page
    {
        Documents,
        RoleRequirements,
        Profile,
        Review,
    }

    public static Uri ApplyUrl(string jobId) => new($"https://my.jobstreet.com/job/{jobId}/apply");

    private static bool ProbablySubmitted(HashSet<FormButton> buttons, Uri url) =>
        buttons.Count == 0 && url.AbsolutePath.StartsWith("/job/", StringComparison.OrdinalIgnoreCase);

    public static ApplyPage Parse(string html, Uri url)
    {
        var document = HtmlText.Parse(html);
        JobStreetPages.ThrowIfBlocked(document, url);

        var buttons = ButtonTestIds
            .Where(button => !CoverLetterButtons.Contains(button.Key) && document.QuerySelector($"[data-testid='{button.Value}']") is not null)
            .Select(button => button.Key)
            .ToHashSet();
        if (PageOf(url) is not { } page)
        {
            return ProbablySubmitted(buttons, url)
                ? ApplyPage.Success(url.AbsolutePath)
                : ApplyPage.Unrecognised($"JobStreet page {url.AbsolutePath}");
        }

        var progress = HtmlText.Line(document.QuerySelector("nav[aria-label='Progress bar'] [aria-current='step']"));
        var fields = page switch
        {
            Page.Documents => [Resume(document)],
            Page.RoleRequirements => Questions(document).ToList(),
            _ => [],
        };
        return new ApplyPage
        {
            Kind = page == Page.Review ? ApplyStepKind.Review : ApplyStepKind.Questions,
            Signature = $"{url.AbsolutePath}|{progress}|{string.Join("|", fields.Select(field => field.Label))}",
            Step = new FormStep { Fields = fields },
            Buttons = buttons,
            Problem = document.QuerySelector("form [aria-invalid='true']") is { } invalid ? $"\"{LabelOf(invalid)}\" is marked invalid" : null,
            CoverLetter = CoverLetterOf(document),
            Review = page == Page.Review ? Review(document) : null,
        };
    }

    private static Page? PageOf(Uri url)
    {
        var path = url.AbsolutePath.TrimEnd('/');
        return ApplyPath().Match(path) is not { Success: true } match ? null
            : match.Groups["step"].Value switch
            {
                "" => Page.Documents,
                "/role-requirements" => Page.RoleRequirements,
                "/profile" => Page.Profile,
                "/review" => Page.Review,
                _ => null,
            };
    }

    private static FormField Resume(IDocument document)
    {
        var chosen = document.QuerySelectorAll(ResumeChoices)
            .FirstOrDefault(radio => IsChecked(radio) && radio.GetAttribute("value") != "dont-include");
        return new FormField
        {
            Id = ResumeFieldId,
            Label = "Resumé",
            Kind = FieldKind.File,
            Required = true,
            Value = chosen is null ? null : LabelOf(chosen),
        };
    }

    private static CoverLetterChoice? CoverLetterOf(IDocument document)
    {
        var radios = document.QuerySelectorAll("input[type='radio'][data-testid^='coverLetter-method-']").ToList();
        if (radios.Count == 0)
        {
            return null;
        }

        return radios.FirstOrDefault(IsChecked)?.GetAttribute("data-testid") switch
        {
            var id when id == ButtonTestIds[FormButton.NoCoverLetter] => CoverLetterChoice.LeftOut,
            var id when id == ButtonTestIds[FormButton.WriteCoverLetter] => CoverLetterChoice.Written,
            _ => CoverLetterChoice.Other,
        };
    }

    /// <summary>Nothing marks a JobStreet question as required, so every one is (appendix).</summary>
    private static IEnumerable<FormField> Questions(IDocument document)
    {
        var seen = new HashSet<string>();
        foreach (var element in document.QuerySelectorAll("[name^='questionnaire.']"))
        {
            var name = element.GetAttribute("name")!;
            if (!seen.Add(name))
            {
                continue;
            }

            if (element.LocalName == "select")
            {
                var selected = element.QuerySelector("option[selected]");
                yield return new FormField
                {
                    Id = element.Id ?? name,
                    Label = LabelOf(element),
                    Kind = FieldKind.Select,
                    Required = true,
                    Options = element.QuerySelectorAll("option").Where(option => option.GetAttribute("value") is { Length: > 0 }).Select(HtmlText.Line).ToList(),
                    Value = selected?.GetAttribute("value") is { Length: > 0 } ? HtmlText.Line(selected) : null,
                };
                continue;
            }

            if (element.GetAttribute("type") is "checkbox" or "radio")
            {
                var group = document.QuerySelectorAll($"input[name='{name}']").ToList();
                var ticked = group.Where(IsChecked).Select(LabelOf).ToList();
                var checkboxes = element.GetAttribute("type") == "checkbox";
                yield return new FormField
                {
                    Id = name,
                    Label = GroupQuestion(element),
                    Kind = checkboxes ? FieldKind.MultiSelect : FieldKind.Radio,
                    Required = true,
                    Options = group.Select(LabelOf).ToList(),
                    Value = ticked.Count == 0 ? null : string.Join(FormField.ListSeparator, ticked),
                };
                continue;
            }

            yield return new FormField
            {
                Id = element.Id ?? name,
                Label = LabelOf(element),
                Kind = element.LocalName == "textarea" ? FieldKind.LongText : FieldKind.Text,
                Required = true,
                Value = element.LocalName == "textarea" ? element.TextContent : element.GetAttribute("value"),
            };
        }
    }

    /// <summary>React keeps <c>aria-checked</c> current; the <c>checked</c> attribute only shows the first render.</summary>
    private static bool IsChecked(IElement input) =>
        input.GetAttribute("aria-checked") is { } aria ? aria == "true" : input.HasAttribute("checked");

    private static string LabelOf(IElement element) =>
        element.Id is { Length: > 0 } id && element.Owner!.QuerySelector($"label[for='{id}']") is { } label
            ? HtmlText.Line(label)
            : element.GetAttribute("aria-label")?.Trim() ?? "";

    /// <summary>A checkbox group's question is the nearest <c>&lt;strong&gt;</c> above its options, outside any label.</summary>
    private static string GroupQuestion(IElement input)
    {
        for (var ancestor = input.ParentElement; ancestor is not null; ancestor = ancestor.ParentElement)
        {
            if (ancestor.QuerySelectorAll("strong").FirstOrDefault(strong => strong.Closest("label") is null) is { } strong)
            {
                return HtmlText.Line(strong);
            }
        }

        return "";
    }

    private static ReviewFacts Review(IDocument document)
    {
        var answered = AnsweredCount().Match(HtmlText.Line(document.QuerySelector("[data-automation='text-answered']")));
        return new ReviewFacts(
            HtmlText.Line(document.QuerySelector("[data-testid='resume-upload']")) is { Length: > 0 } resume ? resume : null,
            answered.Success ? int.Parse(answered.Groups["answered"].Value) : null,
            answered.Success ? int.Parse(answered.Groups["total"].Value) : null,
            IncludesCoverLetter: document.QuerySelector("[data-testid='cover-letter-dont']") is null);
    }

    [GeneratedRegex(@"^/job/\d+/apply(?<step>/[a-z-]+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ApplyPath();

    [GeneratedRegex(@"(?<answered>\d+)\s+out of\s+(?<total>\d+)")]
    private static partial Regex AnsweredCount();
}
