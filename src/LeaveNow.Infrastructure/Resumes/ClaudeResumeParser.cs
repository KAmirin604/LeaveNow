using System.Text.Json;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Claude;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Resumes;

public sealed class ClaudeResumeParser(IClaudeJsonClient claude, IOptions<ClaudeOptions> options) : IResumeParser
{
    private const int MaxAttempts = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ProfileData> ParseAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        var text = PdfText.Extract(pdf);
        var request = new ClaudeJsonRequest(
            options.Value.WritingModel,
            ResumePrompts.System,
            $"<resume>\n{text}\n</resume>",
            ResumePrompts.Schema);

        for (var attempt = 1; ; attempt++)
        {
            var reply = await claude.CompleteAsync(request, cancellationToken);
            try
            {
                return JsonSerializer.Deserialize<ProfileData>(reply, JsonOptions)
                    ?? throw new JsonException("Reply was JSON null.");
            }
            catch (JsonException) when (attempt < MaxAttempts)
            {
                // Malformed reply: ask once more.
            }
            catch (JsonException ex)
            {
                throw new ResumeParseException("Claude's reply couldn't be read as a profile. Please try uploading again.", ex);
            }
        }
    }
}
