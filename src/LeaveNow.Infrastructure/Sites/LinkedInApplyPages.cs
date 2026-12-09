using System.Text.RegularExpressions;
using AngleSharp.Dom;
using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// LinkedIn's Easy Apply dialog, one step at a time (milestone 6b appendix). Element IDs such as <c>_r_28_</c> change
/// on every load but hold while a step is open, so they serve as the adapter's handles; everything is found through
/// <c>data-view-name</c>, <c>componentkey</c>, roles, labels and <c>aria-label</c>.
/// </summary>
public static partial class LinkedInApplyPages
{
    public const string ResumeFieldId = "resume";

    public static readonly IReadOnlyDictionary<FormButton, string> ButtonViewNames = new Dictionary<FormButton, string>
    {
        [FormButton.Next] = "continue-unify",
        [FormButton.Review] = "review-unify",
        [FormButton.Submit] = "submit-unify",
        [FormButton.FollowCompany] = "follow-company-unify",
    };

    /// <summary>Either apply button. LinkedIn dropped data-view-name from it on 2026-12-08, so it is found by its label.</summary>
    public const string ApplyButton = $"[aria-label^='Easy Apply'], {LinkedInPages.CompanySiteApply}";
    public const string Form = "[data-view-name='unified-apply']";

    /// <summary>"Job search safety reminder", shown for some jobs before the Easy Apply dialog opens.</summary>
    public const string SafetyTipsContinue = "[data-view-name='pre-apply-safety-tips-modal-continue-applying']";
    public const string CloseButton = "dialog button[data-dialog-dismiss]";
    public const string UploadButton = "[data-view-name='upload-document-unify']";
    /// <summary>The radiogroup of earlier uploads; the newest is chosen. Its <c>#easyApplyUploadedResumeRef</c> marker is an empty child.</summary>
    public const string ResumeGroup = "fieldset[role='radiogroup']:has(#easyApplyUploadedResumeRef)";

    public static ApplyPage Parse(string html, Uri url)
    {
        var document = HtmlText.Parse(html);
        LinkedInPages.ThrowIfBlocked(document, url);

        var form = document.QuerySelector(Form);
        if (form is null)
        {
            return IsSubmitted(document) ? ApplyPage.Success(url.AbsolutePath) : ApplyPage.Unrecognised("no Easy Apply form and no submitted application");
        }

        var column = form.QuerySelector("[data-testid='lazy-column']");
        if (column is null)
        {
            return ApplyPage.Unrecognised("an Easy Apply form without a step");
        }

        var progress = form.QuerySelectorAll("p").Select(HtmlText.Line).FirstOrDefault(text => PagesProgress().IsMatch(text)) ?? "";
        var buttons = ButtonViewNames
            .Where(button => button.Key != FormButton.FollowCompany && form.QuerySelector($"button[data-view-name='{button.Value}']") is not null)
            .Select(button => button.Key)
            .ToHashSet();
        var fields = Fields(column).ToList();
        var reviewHeading = column.QuerySelectorAll("h3").Any(h3 => HtmlText.Line(h3) == "Review your application");
        var review = reviewHeading || buttons.Contains(FormButton.Submit);
        var onePage = review && !reviewHeading;
        var follow = column.QuerySelector($"[data-view-name='{ButtonViewNames[FormButton.FollowCompany]}']");

        return new ApplyPage
        {
            Kind = review ? ApplyStepKind.Review : ApplyStepKind.Questions,
            Signature = $"{progress}|{HtmlText.Line(column.QuerySelector("p, h3"))}|{string.Join("|", fields.Select(field => field.Label))}",
            Step = new FormStep { Fields = review && !onePage ? [] : fields },
            Buttons = buttons,
            Problem = Problem(form),
            Corrections = follow?.GetAttribute("aria-checked") == "true" ? [FormButton.FollowCompany] : [],
            Review = review ? new ReviewFacts(onePage ? fields.FirstOrDefault(f => f.Id == ResumeFieldId)?.Value : ReviewedResume(column)) : null,
        };
    }

    /// <summary>
    /// Seen once: after Submit the dialog and the apply button are gone and the job shows "Application submitted".
    /// </summary>
    private static bool IsSubmitted(IDocument document) =>
        document.QuerySelector(ApplyButton) is null
        && document.QuerySelectorAll("p").Any(p => HtmlText.Line(p) == "Application submitted");

    private static IEnumerable<FormField> Fields(IElement column)
    {
        var resumes = column.QuerySelector("#easyApplyUploadedResumeRef")?.Closest("fieldset[role='radiogroup']");
        if (column.QuerySelector(UploadButton) is not null || resumes is not null)
        {
            var chosen = resumes?.QuerySelector("[role='radio'][aria-checked='true']");
            yield return new FormField
            {
                Id = ResumeFieldId,
                Label = "Resume",
                Kind = FieldKind.File,
                Required = true,
                Value = chosen?.GetAttribute("aria-label"),
            };
        }

        foreach (var element in column.QuerySelectorAll("fieldset[role='radiogroup'], input, select, textarea"))
        {
            if (resumes is not null && (element == resumes || resumes.Contains(element)) || element.Closest("fieldset[role='radiogroup']") is { } group && group != element)
            {
                continue;
            }

            if (element.LocalName == "fieldset")
            {
                if (RadioGroup(element) is { } radios)
                {
                    yield return radios;
                }

                continue;
            }

            if (element.GetAttribute("type") is "hidden" or "file" or "checkbox" or "radio")
            {
                continue;
            }

            var label = LabelOf(element);
            if (label.Length == 0)
            {
                continue;
            }

            yield return new FormField
            {
                Id = element.Id ?? "",
                Label = label.TrimEnd('*').Trim(),
                Kind = element.LocalName switch
                {
                    "select" => FieldKind.Select,
                    "textarea" => FieldKind.LongText,
                    _ => element.GetAttribute("type") == "number" ? FieldKind.Number : FieldKind.Text,
                },
                Required = element.HasAttribute("required") || label.EndsWith('*'),
                Options = element.LocalName == "select" ? Options(element) : [],
                Value = element.LocalName switch
                {
                    "select" => element.QuerySelector("option[selected]") is { } selected && selected.GetAttribute("value") is { Length: > 0 } ? HtmlText.Line(selected) : null,
                    "textarea" => element.TextContent,
                    _ => element.GetAttribute("value"),
                },
            };
        }
    }

    /// <summary>
    /// Each radio carries the question as its <c>aria-label</c> and its option in a <c>label[for]</c>. Radios have no
    /// <c>required</c> attribute; the question text above them ends in "*" instead.
    /// </summary>
    private static FormField? RadioGroup(IElement fieldset)
    {
        var inputs = fieldset.QuerySelectorAll("input[type='radio']").ToList();
        var question = fieldset.QuerySelector("[role='radio']")?.GetAttribute("aria-label")?.Trim();
        if (inputs.Count == 0 || string.IsNullOrEmpty(question) || inputs[0].GetAttribute("name") is not { Length: > 0 } name)
        {
            return null;
        }

        var wrapper = fieldset.Closest("[componentkey^='easyApplyFieldFocus']") ?? fieldset.ParentElement!;
        var options = inputs.Select(input => (Input: input, Text: OptionLabel(fieldset, input))).ToList();
        var chosen = options.FirstOrDefault(option =>
            option.Input.HasAttribute("checked") || option.Input.Closest("[role='radio']")?.GetAttribute("aria-checked") == "true");
        return new FormField
        {
            Id = name,
            Label = question,
            Kind = FieldKind.Radio,
            Required = HtmlText.Line(wrapper).Contains(question + "*", StringComparison.Ordinal),
            Options = options.Select(option => option.Text).ToList(),
            Value = chosen.Input is null ? null : chosen.Text,
        };
    }

    /// <summary>The option's <c>label[for]</c> is empty; its text sits beside it inside the <c>[role=radio]</c>.</summary>
    private static string OptionLabel(IElement fieldset, IElement input) =>
        HtmlText.Line(input.Closest("[role='radio']")) is { Length: > 0 } text ? text : HtmlText.Line(fieldset.QuerySelector($"label[for='{input.Id}']"));

    private static string LabelOf(IElement element)
    {
        var owner = element.Owner!;
        var label = element.Id is { Length: > 0 } id ? owner.QuerySelector($"label[for='{id}']") : null;
        return label is not null ? HtmlText.Line(label) : element.GetAttribute("aria-label")?.Trim() ?? "";
    }

    private static List<string> Options(IElement select) =>
        select.QuerySelectorAll("option")
            .Where(option => option.GetAttribute("value") is { Length: > 0 } && !option.HasAttribute("disabled"))
            .Select(HtmlText.Line)
            .ToList();

    /// <summary>
    /// The review's resume card names the file just before its preview link; some cards have no preview link, and then
    /// the name is the paragraph holding a document file name.
    /// </summary>
    private static string? ReviewedResume(IElement column) =>
        column.QuerySelector("[data-view-name='preview-document']")?.PreviousElementSibling is { } name
            ? HtmlText.Line(name)
            : column.QuerySelectorAll("p").Select(HtmlText.Line).FirstOrDefault(text => DocumentName().IsMatch(text));

    [GeneratedRegex(@"^\S.*\.(pdf|docx?)$", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentName();

    /// <summary>
    /// Not yet seen on LinkedIn: a refused step is assumed to mark a field <c>aria-invalid</c> or fill an
    /// <c>error-message-</c> element. A step that doesn't change after Next is caught either way.
    /// </summary>
    private static string? Problem(IElement form)
    {
        var message = form.QuerySelectorAll("[id^='error-message-']").Select(HtmlText.Line).FirstOrDefault(text => text.Length > 0);
        if (message is not null)
        {
            return message;
        }

        return form.QuerySelector("[aria-invalid='true']") is { } invalid ? $"\"{LabelOf(invalid).TrimEnd('*')}\" is marked invalid" : null;
    }

    [GeneratedRegex(@"^\d+/\d+ pages$")]
    private static partial Regex PagesProgress();
}
