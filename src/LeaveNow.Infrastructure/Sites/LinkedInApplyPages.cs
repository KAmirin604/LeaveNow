using System.Text.RegularExpressions;
using AngleSharp.Dom;
using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// LinkedIn's Easy Apply dialog, one step at a time (milestone 6b appendix). Element IDs such as <c>_r_28_</c> change
/// on every load but hold while a step is open, so they serve as the adapter's handles. On 2026-12-08 LinkedIn removed
/// every <c>data-view-name</c>, so everything is found through the screen marker, button text, <c>componentkey</c>,
/// roles, labels and <c>aria-label</c>.
/// </summary>
public static partial class LinkedInApplyPages
{
    public const string ResumeFieldId = "resume";

    /// <summary>The form's buttons, by the text they show.</summary>
    public static readonly IReadOnlyDictionary<FormButton, string> ButtonTexts = new Dictionary<FormButton, string>
    {
        [FormButton.Next] = "Next",
        [FormButton.Review] = "Review",
        [FormButton.Submit] = "Submit application",
    };

    /// <summary>Either apply button, found by its label.</summary>
    public const string ApplyButton = $"[aria-label^='Easy Apply'], {LinkedInPages.CompanySiteApply}";
    public const string Form = "[data-sdui-screen$='.EasyApply']";

    /// <summary>
    /// "Job search safety reminder", shown for some jobs before the Easy Apply dialog opens. Its button was found by a
    /// view name that is gone now; its text isn't captured yet, so the view name says what it probably reads.
    /// </summary>
    public const string SafetyTipsContinueText = "Continue applying";
    public const string CloseButton = "dialog button[data-dialog-dismiss]";
    public const string UploadButtonText = "Upload resume";
    /// <summary>The "Follow [company] to stay up to date with their page" checkbox on the review step.</summary>
    public const string FollowCompany = "[aria-label^='Follow ']";
    /// <summary>The radiogroup of earlier uploads; the newest is chosen. Its <c>#easyApplyUploadedResumeRef</c> marker is an empty child.</summary>
    public const string ResumeGroup = "fieldset[role='radiogroup']:has(#easyApplyUploadedResumeRef)";
    public const string ResumePreview = "a[href*='/ambry/']";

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
        var shown = form.QuerySelectorAll("button").Select(HtmlText.Line).ToHashSet();
        var buttons = ButtonTexts.Where(button => shown.Contains(button.Value)).Select(button => button.Key).ToHashSet();
        var fields = Fields(column).ToList();
        var reviewHeading = column.QuerySelectorAll("h3").Any(h3 => HtmlText.Line(h3) == "Review your application");
        var review = reviewHeading || buttons.Contains(FormButton.Submit);
        var onePage = review && !reviewHeading;
        var follow = column.QuerySelectorAll(FollowCompany).FirstOrDefault(box => box.QuerySelector("input[type='checkbox']") is not null);

        return new ApplyPage
        {
            Kind = review ? ApplyStepKind.Review : ApplyStepKind.Questions,
            Signature = $"{progress}|{HtmlText.Line(column.QuerySelector("p, h3"))}|{string.Join("|", fields.Select(field => field.Label))}",
            Step = new FormStep { Fields = review && !onePage ? [] : fields },
            Buttons = buttons,
            Problem = Problem(form),
            Corrections = follow is not null && IsTicked(follow) ? [FormButton.FollowCompany] : [],
            Review = review ? new ReviewFacts(onePage ? fields.FirstOrDefault(f => f.Id == ResumeFieldId)?.Value : ReviewedResume(column)) : null,
        };
    }

    /// <summary>
    /// Seen once: after Submit the dialog and the apply button are gone and the job shows "Application submitted".
    /// </summary>
    private static bool IsSubmitted(IDocument document) =>
        document.QuerySelector(ApplyButton) is null
        && document.QuerySelectorAll("p").Any(p => HtmlText.Line(p) == "Application submitted");

    /// <summary>A custom checkbox or radio says it is ticked through <c>aria-checked</c> (until 2026-12-08) or its input's <c>checked</c>.</summary>
    private static bool IsTicked(IElement control) =>
        control.GetAttribute("aria-checked") == "true"
        || control.Closest("[role='radio'], [role='checkbox']")?.GetAttribute("aria-checked") == "true"
        || (control.LocalName == "input" ? control : control.QuerySelector("input[type='checkbox'], input[type='radio']"))?.HasAttribute("checked") == true;

    private static IEnumerable<FormField> Fields(IElement column)
    {
        var resumes = column.QuerySelector("#easyApplyUploadedResumeRef")?.Closest("fieldset[role='radiogroup']");
        if (column.QuerySelectorAll("button").Any(button => HtmlText.Line(button) == UploadButtonText) || resumes is not null)
        {
            var chosen = resumes?.QuerySelectorAll("input[type='radio']").FirstOrDefault(IsTicked);
            yield return new FormField
            {
                Id = ResumeFieldId,
                Label = "Resume",
                Kind = FieldKind.File,
                Required = true,
                Value = chosen is null ? null : chosen.GetAttribute("aria-label") ?? chosen.Closest("[aria-label]")?.GetAttribute("aria-label"),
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
    /// Until 2026-12-08 each radio sat in a <c>[role=radio]</c> carrying the question as its <c>aria-label</c>. Radios
    /// have no <c>required</c> attribute; the question text above them ends in "*" instead, and that text is the
    /// question when no <c>[role=radio]</c> is left.
    /// </summary>
    private static FormField? RadioGroup(IElement fieldset)
    {
        var inputs = fieldset.QuerySelectorAll("input[type='radio']").ToList();
        var wrapper = fieldset.Closest("[componentkey^='easyApplyFieldFocus']") ?? fieldset.ParentElement!;
        var question = fieldset.QuerySelector("[role='radio']")?.GetAttribute("aria-label")?.Trim() ?? QuestionAbove(fieldset);
        if (inputs.Count == 0 || string.IsNullOrEmpty(question) || inputs[0].GetAttribute("name") is not { Length: > 0 } name)
        {
            return null;
        }

        var options = inputs.Select(input => (Input: input, Text: OptionLabel(input))).ToList();
        var chosen = options.FirstOrDefault(option => IsTicked(option.Input));
        return new FormField
        {
            Id = name,
            Label = question,
            Kind = FieldKind.Radio,
            Required = MarkedRequired(wrapper, question) || MarkedRequired(wrapper.ParentElement, question),
            Options = options.Select(option => option.Text).ToList(),
            Value = chosen.Input is null ? null : chosen.Text,
        };
    }

    /// <summary>The question followed by "*", with or without a space between: "Notice Period*" and "Willing to work onsite opportunity *" both occur.</summary>
    private static bool MarkedRequired(IElement? around, string question) =>
        around is not null && string.Concat(HtmlText.Line(around).Where(c => !char.IsWhiteSpace(c)))
            .Contains(string.Concat(question.Where(c => !char.IsWhiteSpace(c))) + "*", StringComparison.Ordinal);

    /// <summary>The nearest text before the group that isn't inside it, such as <c>&lt;p&gt;Notice Period*&lt;/p&gt;</c>.</summary>
    private static string? QuestionAbove(IElement fieldset)
    {
        for (var node = fieldset; node.ParentElement is { } parent && parent.GetAttribute("data-testid") != "lazy-column"; node = parent)
        {
            var text = parent.QuerySelectorAll("p, legend")
                .Where(element => !fieldset.Contains(element) && element.CompareDocumentPosition(fieldset).HasFlag(DocumentPositions.Following))
                .Select(HtmlText.Line)
                .LastOrDefault(line => line.Length > 0);
            if (text is not null)
            {
                return text.TrimEnd('*').Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// The option's <c>label[for]</c> is empty. Its text sits beside the input inside the largest element that holds
    /// no other option: the <c>[role=radio]</c> until 2026-12-08.
    /// </summary>
    private static string OptionLabel(IElement input)
    {
        if (HtmlText.Line(input.Closest("[role='radio']")) is { Length: > 0 } text)
        {
            return text;
        }

        var own = input;
        while (own.ParentElement is { } parent && parent.LocalName != "fieldset" && parent.QuerySelectorAll("input[type='radio']").Length == 1)
        {
            own = parent;
        }

        return HtmlText.Line(own) is { Length: > 0 } line ? line : input.GetAttribute("aria-label")?.Trim() ?? "";
    }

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
        column.QuerySelector(ResumePreview)?.PreviousElementSibling is { } name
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
