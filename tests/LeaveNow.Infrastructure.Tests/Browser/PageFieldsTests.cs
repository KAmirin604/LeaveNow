using LeaveNow.Core.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Tests;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Browser;

/// <summary>Fills question radios shaped like LinkedIn's from 2026-12-10, in a real headless Chrome.</summary>
public sealed class PageFieldsTests : IDisposable
{
    private const string Group = "radio-group-_r_3k_";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-pagefields-tests-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Chrome can hold profile files for a moment after it exits; the OS temp cleanup gets them later.
        }
    }

    /// <summary>
    /// Each option's input carries the question as its aria-label and hides off-screen; an empty label for it is the
    /// circle the user clicks, and the option's text sits in a sibling.
    /// </summary>
    private static string Radios(string labelStyle) => $$"""
        <style>
          input[type=radio] { position: absolute; left: -9999px; }
          label { display: inline-block; width: 20px; height: 20px; border: 1px solid #333; border-radius: 50%; {{labelStyle}} }
        </style>
        <p>Willing to work under 2 years contract  opportunity *</p>
        <fieldset role="radiogroup">
          <div>
            <div><div><div><input id="_r_3m_" aria-label="Willing to work under 2 years contract  opportunity " type="radio" name="{{Group}}"><label for="_r_3m_"></label></div><div><p>Yes</p></div></div></div>
            <div><div><div><input id="_r_3o_" aria-label="Willing to work under 2 years contract  opportunity " type="radio" name="{{Group}}"><label for="_r_3o_"></label></div><div><p>No</p></div></div></div>
          </div>
        </fieldset>
        """;

    private static readonly FormField Field = new()
    {
        Id = Group,
        Label = "Willing to work under 2 years contract  opportunity",
        Kind = FieldKind.Radio,
        Required = true,
        Options = ["Yes", "No"],
    };

    private async Task<string?> FillAndReadAsync(string html, string answer)
    {
        var path = Path.Combine(_dataDirectory, $"page-{Guid.NewGuid():N}.html");
        await File.WriteAllTextAsync(path, $"<html><head><title>Test</title></head><body>{html}</body></html>");
        await using var session = new BrowserSession(
            MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
            MsOptions.Create(new BrowserOptions { Headless = true, PageSettleTime = TimeSpan.Zero }),
            TimeProvider.System);
        var page = await session.PageAsync();
        await page.GotoAsync(new Uri(path).AbsoluteUri);

        await PageFields.FillAsync(page, Field, answer);

        var step = await PageFields.WithLiveValuesAsync(page, new FormStep { Fields = [Field] });
        return step.Fields.Single().Value;
    }

    [Theory]
    [InlineData("Yes")]
    [InlineData("No")]
    public async Task A_radio_whose_input_is_hidden_is_ticked_through_its_empty_label(string answer)
    {
        Assert.Equal(answer, await FillAndReadAsync(Radios(""), answer));
    }

    [Theory]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "3 years", "3")]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "1 year", "1")]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "2.5 yrs", "2.5")]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "5+ years", "5")]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "Less than 1 year", "Less than 1 year")]
    [InlineData("How many years of work experience do you have with ASP.NET Core?", "3", "3")]
    [InlineData("What is your notice period?", "3 years", "3 years")]
    public void A_years_box_gets_only_the_number(string question, string answer, string typed)
    {
        var field = new FormField { Id = "x", Label = question, Kind = FieldKind.Text };

        Assert.Equal(typed, PageFields.ForTextBox(field, answer));
    }

    [Fact]
    public async Task A_radio_whose_label_cannot_be_clicked_is_ticked_from_script()
    {
        Assert.Equal("No", await FillAndReadAsync(Radios("display: none;"), "No"));
    }

    /// <summary>Seen on 2026-12-10: LinkedIn swaps a ticked option for a copy with a new id, and its label follows.</summary>
    private const string RedrawsTickedOption = """
        <script>
          document.addEventListener('change', event => {
            const old = event.target;
            const fresh = old.cloneNode();
            fresh.id = old.id + 'redrawn';
            const label = document.querySelector('label[for="' + old.id + '"]');
            old.replaceWith(fresh);
            fresh.checked = true;
            if (label) label.htmlFor = fresh.id;
          });
        </script>
        """;

    [Theory]
    [InlineData("")]
    [InlineData("display: none;")]
    public async Task A_radio_redrawn_with_a_new_id_once_ticked_still_counts_as_ticked(string labelStyle)
    {
        Assert.Equal("Yes", await FillAndReadAsync(Radios(labelStyle) + RedrawsTickedOption, "Yes"));
    }
}
