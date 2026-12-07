using System.Text.Json;
using LeaveNow.Core.Applying;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>
/// The browser half of filling a form, shared by both sites' adapters. A <c>&lt;select&gt;</c>'s choice and a
/// checkbox's state live in the DOM, not the HTML, so values are read here. Radios and checkboxes are set by clicking
/// their labels, as a user would, because both sites render them as custom controls.
/// </summary>
public static class PageFields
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

    private const string ReadGroup = """
        name => [...document.querySelectorAll('input')].filter(input => input.name === name).map(input => ({
          id: input.id,
          label: ((document.querySelector('label[for="' + CSS.escape(input.id) + '"]')?.textContent ?? '').trim()
            || (input.closest('[role="radio"], [role="checkbox"]')?.textContent ?? '')).replace(/\s+/g, ' ').trim(),
          checked: input.checked,
          custom: !!input.closest('[role="radio"], [role="checkbox"]'),
        }))
        """;

    /// <param name="Custom">Inside a <c>[role=radio]</c> or <c>[role=checkbox]</c> element, which takes the click: LinkedIn's labels are empty.</param>
    private sealed record GroupInput(string Id, string Label, bool Checked, bool Custom);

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
                await page.Locator($"[id='{field.Id}']").FillAsync(answer);
                break;
            case FieldKind.Select:
                await page.Locator($"[id='{field.Id}']").SelectOptionAsync(new SelectOptionValue { Label = answer });
                break;
            case FieldKind.Radio:
                var radio = (await GroupAsync(page, field.Id)).FirstOrDefault(input => input.Label == answer)
                    ?? throw new ApplyFormException($"\"{field.Label}\" has no option \"{answer}\" on the page.");
                await ClickLabelAsync(page, radio);
                break;
            case FieldKind.MultiSelect:
                var wanted = field.Ticked(answer);
                foreach (var box in await GroupAsync(page, field.Id))
                {
                    if (box.Checked != wanted.Contains(box.Label))
                    {
                        await ClickLabelAsync(page, box);
                    }
                }

                break;
            default:
                throw new ApplyFormException($"LeaveNow can't fill a {field.Kind} field (\"{field.Label}\").");
        }
    }

    private static bool IsControl(FormField field) => field.Kind is FieldKind.Text or FieldKind.LongText or FieldKind.Number or FieldKind.Select;

    private static async Task<List<GroupInput>> GroupAsync(IPage page, string name)
    {
        var inputs = await page.EvaluateAsync<JsonElement>(ReadGroup, name);
        return inputs.EnumerateArray()
            .Select(input => new GroupInput(input.GetProperty("id").GetString()!, input.GetProperty("label").GetString()!, input.GetProperty("checked").GetBoolean(), input.GetProperty("custom").GetBoolean()))
            .ToList();
    }

    private static Task ClickLabelAsync(IPage page, GroupInput input) =>
        page.Locator(input.Custom
            ? $"[role='radio']:has([id='{input.Id}']), [role='checkbox']:has([id='{input.Id}'])"
            : $"label[for='{input.Id}']").First.ClickAsync();
}
