using System.Text.Json;
using System.Text.RegularExpressions;
using LeaveNow.Core.Applying;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// The browser half of filling a form, shared by both sites' adapters. A <c>&lt;select&gt;</c>'s choice and a
/// checkbox's state live in the DOM, not the HTML, so values are read here. Radios and checkboxes are set by clicking
/// their labels, as a user would, because both sites render them as custom controls.
/// </summary>
public static partial class PageFields
{
    private const string ReadControls = """
        ids => ids.map(id => {
          const el = document.getElementById(id);
          if (!el) return null;
          if (el.tagName === 'SELECT') {
            const option = el.selectedIndex >= 0 ? el.options[el.selectedIndex] : null;
            return option && option.value !== '' ? option.text.replace(/\s+/g, ' ').trim() : '';
          }
          return el.value;
        })
        """;

    /// <summary>
    /// An option's text is its label's, else its <c>[role=radio]</c>'s, else that of the largest element around it
    /// holding no other option: LinkedIn's labels are empty, and it dropped those roles on 2026-12-08.
    /// </summary>
    private const string ReadGroup = """
        name => {
          const group = [...document.querySelectorAll('input')].filter(input => input.name === name);
          const text = el => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();
          const own = input => {
            let el = input;
            while (el.parentElement && el.parentElement.tagName !== 'FIELDSET'
              && group.filter(other => el.parentElement.contains(other)).length === 1) el = el.parentElement;
            return el;
          };
          return group.map(input => {
            const label = text(document.querySelector('label[for="' + CSS.escape(input.id) + '"]'));
            const role = input.closest('[role="radio"], [role="checkbox"]');
            return {
              id: input.id,
              label: label || text(role) || text(own(input)) || (input.getAttribute('aria-label') ?? '').trim(),
              checked: input.checked,
              custom: !!role,
              labelled: !!document.querySelector('label[for="' + CSS.escape(input.id) + '"]'),
            };
          });
        }
        """;

    /// <param name="Custom">Inside a <c>[role=radio]</c> or <c>[role=checkbox]</c> element, which takes the click.</param>
    /// <param name="Labelled">
    /// It has a <c>label[for]</c>, which takes the click even when empty: since about 2026-12-10 LinkedIn draws the
    /// circle with an empty label and hides the input, so a click on the input's spot misses.
    /// </param>
    private sealed record GroupInput(string Id, string Label, bool Checked, bool Custom, bool Labelled);

    /// <summary>The step's fields with the values the page holds now. The resume field keeps what the parser read.</summary>
    public static async Task<FormStep> WithLiveValuesAsync(IPage page, FormStep step)
    {
        var controls = step.Fields.Where(IsControl).ToList();
        var values = await page.EvaluateAsync<string?[]>(ReadControls, controls.Select(field => field.Id).ToArray());
        var live = controls.Zip(values).ToDictionary(pair => pair.First.Id, pair => pair.Second);

        var fields = new List<FormField>();
        foreach (var field in step.Fields)
        {
            if (IsControl(field))
            {
                fields.Add(field with { Value = live[field.Id] is { Length: > 0 } value ? value : null });
            }
            else if (field.Kind is FieldKind.Radio or FieldKind.MultiSelect)
            {
                var ticked = (await GroupAsync(page, field.Id)).Where(input => input.Checked).Select(input => input.Label).ToList();
                fields.Add(field with { Value = ticked.Count == 0 ? null : string.Join(FormField.ListSeparator, ticked) });
            }
            else
            {
                fields.Add(field);
            }
        }

        return step with { Fields = fields };
    }

    public static async Task FillAsync(IPage page, FormField field, string answer)
    {
        switch (field.Kind)
        {
            case FieldKind.Text or FieldKind.LongText or FieldKind.Number:
                await page.Locator($"[id='{field.Id}']").FillAsync(ForTextBox(field, answer));
                break;
            case FieldKind.Select:
                await page.Locator($"[id='{field.Id}']").SelectOptionAsync(new SelectOptionValue { Label = answer });
                break;
            case FieldKind.Radio:
                var radio = (await GroupAsync(page, field.Id)).FirstOrDefault(input => input.Label == answer)
                    ?? throw new ApplyFormException($"\"{field.Label}\" has no option \"{answer}\" on the page.");
                if (!radio.Checked)
                {
                    await ClickLabelAsync(page, field.Id, radio);
                }

                break;
            case FieldKind.MultiSelect:
                var wanted = field.Ticked(answer);
                foreach (var label in (await GroupAsync(page, field.Id)).Select(box => box.Label).ToList())
                {
                    // Read again each time: a click can redraw the other boxes with new ids.
                    var box = await OptionAsync(page, field.Id, label);
                    if (box.Checked != wanted.Contains(label))
                    {
                        await ClickLabelAsync(page, field.Id, box);
                    }
                }

                break;
            default:
                throw new ApplyFormException($"LeaveNow can't fill a {field.Kind} field (\"{field.Label}\").");
        }
    }

    /// <summary>
    /// LinkedIn's "How many years…" boxes are plain text boxes that only take a number, and say "Invalid input" to
    /// "3 years". Answers saved for dropdowns keep their words, so the number is taken out only when typing.
    /// </summary>
    public static string ForTextBox(FormField field, string answer) =>
        field.Label.StartsWith("How many years", StringComparison.OrdinalIgnoreCase) && YearsAnswer().Match(answer.Trim()) is { Success: true } years
            ? years.Groups["number"].Value
            : answer;

    [GeneratedRegex(@"^(?<number>\d+(\.\d+)?)\s*\+?\s*(years?|yrs?)$", RegexOptions.IgnoreCase)]
    private static partial Regex YearsAnswer();

    private static bool IsControl(FormField field) => field.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Number or FieldKind.Select;

    private static async Task<List<GroupInput>> GroupAsync(IPage page, string name)
    {
        var inputs = await page.EvaluateAsync<JsonElement>(ReadGroup, name);
        return inputs.EnumerateArray()
            .Select(input => new GroupInput(
                input.GetProperty("id").GetString()!,
                input.GetProperty("label").GetString()!,
                input.GetProperty("checked").GetBoolean(),
                input.GetProperty("custom").GetBoolean(),
                input.GetProperty("labelled").GetBoolean()))
            .ToList();
    }

    public static readonly TimeSpan ClickTimeout = TimeSpan.FromSeconds(5);

    /// <summary>How often, and how many times, a click's result is looked for before it counts as not taken.</summary>
    private static readonly TimeSpan SettleCheckEvery = TimeSpan.FromMilliseconds(200);
    private const int SettleChecks = 5;

    /// <summary>
    /// Clicks where a user would. If the box didn't change, as when the clicked element is hidden or covered, the input
    /// is clicked from script, which fires the same events; if it still didn't change, the field can't be filled.
    /// The result is read by the group's name and the option's text, because LinkedIn redraws a ticked option with a new id.
    /// </summary>
    private static async Task ClickLabelAsync(IPage page, string group, GroupInput input)
    {
        var timeout = new LocatorClickOptions { Timeout = (float)ClickTimeout.TotalMilliseconds };
        var target = input.Custom ? page.Locator($"[role='radio']:has([id='{input.Id}']), [role='checkbox']:has([id='{input.Id}'])").First
            : input.Labelled ? page.Locator($"label[for='{input.Id}']").First
            : page.Locator($"[id='{input.Id}']");
        try
        {
            await target.ClickAsync(input.Custom || input.Labelled ? timeout : new() { Timeout = timeout.Timeout, Force = true });
        }
        catch (Exception exception) when (exception is PlaywrightException or System.TimeoutException)
        {
            // Hidden, covered or off-screen; the check below clicks the input from script instead.
        }

        if (await ChangedAsync(page, group, input))
        {
            return;
        }

        var fresh = await OptionAsync(page, group, input.Label);
        await page.Locator($"[id='{fresh.Id}']").EvaluateAsync("el => el.click()");
        if (!await ChangedAsync(page, group, input))
        {
            throw new ApplyFormException($"Clicking \"{input.Label}\" didn't {(input.Checked ? "untick" : "tick")} it.");
        }
    }

    private static async Task<bool> ChangedAsync(IPage page, string group, GroupInput before)
    {
        for (var check = 0; check < SettleChecks; check++)
        {
            if ((await GroupAsync(page, group)).FirstOrDefault(input => input.Label == before.Label) is { } now && now.Checked != before.Checked)
            {
                return true;
            }

            await Task.Delay(SettleCheckEvery);
        }

        return false;
    }

    private static async Task<GroupInput> OptionAsync(IPage page, string group, string label) =>
        (await GroupAsync(page, group)).FirstOrDefault(input => input.Label == label)
        ?? throw new ApplyFormException($"The option \"{label}\" is no longer on the page.");
}
