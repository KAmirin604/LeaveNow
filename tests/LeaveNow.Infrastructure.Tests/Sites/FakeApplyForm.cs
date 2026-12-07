using LeaveNow.Core.Applying;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public sealed class FakeApplyForm(Func<string, Uri, ApplyPage> parse, IReadOnlyList<(string Html, Uri Url)> steps) : IApplyForm
{
    private int _index;

    public Dictionary<string, string?> Live { get; } = [];
    public List<(string Label, string Answer)> Filled { get; } = [];
    public List<string> Uploads { get; } = [];
    public List<FormButton> Pressed { get; } = [];
    public int? StuckAt { get; init; }
    public string? ReviewShowsResume { get; init; }
    public Exception? SubmitThrows { get; init; }

    public Task<ApplyPage> ReadAsync(CancellationToken cancellationToken)
    {
        var (html, url) = steps[_index];
        var page = parse(html, url);
        var fields = page.Step.Fields.Select(field => field.Kind == FieldKind.File
                ? field with { Value = Uploads.LastOrDefault() ?? field.Value }
                : Live.TryGetValue(field.Label, out var value) ? field with { Value = value } : field)
            .ToList();
        return Task.FromResult(page with
        {
            Step = new FormStep { Fields = fields },
            Corrections = page.Corrections.Where(correction => !Pressed.Contains(correction)).ToList(),
            Review = page.Review is { } review ? review with { AttachedResume = ReviewShowsResume ?? Uploads.LastOrDefault() ?? review.AttachedResume } : null,
        });
    }

    public Task FillAsync(FormField field, string answer, CancellationToken cancellationToken)
    {
        Filled.Add((field.Label, answer));
        Live[field.Label] = answer;
        return Task.CompletedTask;
    }

    public Task UploadResumeAsync(ResumeFile resume, CancellationToken cancellationToken)
    {
        Uploads.Add(resume.UploadName);
        return Task.CompletedTask;
    }

    public async Task PressAsync(FormButton button, CancellationToken cancellationToken)
    {
        var page = await ReadAsync(cancellationToken);
        if (button is FormButton.Next or FormButton.Review or FormButton.Submit && !page.Buttons.Contains(button))
        {
            throw new InvalidOperationException($"Step {_index} has no {button} button.");
        }

        Pressed.Add(button);
        if (button == FormButton.Submit && SubmitThrows is { } exception)
        {
            throw exception;
        }

        if (button is FormButton.Next or FormButton.Review or FormButton.Submit && _index != StuckAt)
        {
            _index = Math.Min(_index + 1, steps.Count - 1);
        }
    }

    public Task<byte[]?> ScreenshotAsync(CancellationToken cancellationToken) => Task.FromResult<byte[]?>([0x89, (byte)'P', (byte)'N', (byte)'G', (byte)_index]);
}
