using System.Text;
using System.Text.Json;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Claude;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Tailoring;

public sealed class ClaudeResumeTailor(IClaudeJsonClient claude, IOptions<ClaudeOptions> options) : IResumeTailor
{
    private const int MaxAttempts = 2;

    private static readonly JsonSerializerOptions ReplyJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<TailoredContent> TailorAsync(
        JobPosting job,
        ProfileData profile,
        FullScore? score,
        IReadOnlyList<string> unsupportedClaims,
        IReadOnlyList<string> notes,
        CancellationToken cancellationToken)
    {
        var message = new StringBuilder();
        AppendNumberedProfileWithoutContact(message, profile);
        message.AppendLine("<job>");
        message.AppendLine($"<title>{job.Title}</title>");
        message.AppendLine($"<company>{job.Company}</company>");
        message.AppendLine("<description>");
        message.AppendLine(job.Description);
        message.AppendLine("</description>");
        message.AppendLine("</job>");
        message.AppendLine("<missing_skills>");
        foreach (var skill in score?.MissingSkills ?? [])
        {
            message.AppendLine($"- {skill}");
        }

        message.AppendLine("</missing_skills>");
        if (unsupportedClaims.Count > 0)
        {
            message.AppendLine("<rejected_claims>");
            foreach (var claim in unsupportedClaims)
            {
                message.AppendLine($"- {claim}");
            }

            message.AppendLine("</rejected_claims>");
        }

        if (notes.Count > 0)
        {
            message.AppendLine("<candidate_notes>");
            foreach (var note in notes)
            {
                message.AppendLine($"- {note}");
            }

            message.AppendLine("</candidate_notes>");
        }

        var request = new ClaudeJsonRequest(options.Value.WritingModel, TailoringPrompts.TailorSystem, message.ToString(), TailoringPrompts.TailorSchema);
        return await AskAsync(request, "tailoring", (TailoredContent content) =>
        {
            try
            {
                TailoredResumeBuilder.Build(content, profile);
            }
            catch (TailoringException exception)
            {
                throw new JsonException(exception.Message, exception);
            }

            return CoverLetter.ParagraphsOf(content.CoverLetter).Count > 0
                ? content
                : throw new JsonException("The reply has no cover letter.");
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> VerifyAsync(TailoredContent content, ProfileData profile, CancellationToken cancellationToken)
    {
        var message = new StringBuilder();
        AppendNumberedProfileWithoutContact(message, profile);
        message.AppendLine("<claims>");
        message.AppendLine(JsonSerializer.Serialize(TailoredResumeBuilder.Claims(content, profile), PromptJson));
        message.AppendLine("</claims>");

        var request = new ClaudeJsonRequest(
            options.Value.WritingModel, TailoringPrompts.VerifySystem, message.ToString(), TailoringPrompts.VerifySchema, MaxTokens: 4000);
        return await AskAsync(request, "verification", (VerifyReply reply) =>
            (IReadOnlyList<string>)reply.Unsupported.Select(u => $"{u.Claim.Trim()} ({u.Reason.Trim()})").ToList(), cancellationToken);
    }

    private async Task<TResult> AskAsync<TReply, TResult>(
        ClaudeJsonRequest request, string stage, Func<TReply, TResult> read, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var reply = await claude.CompleteAsync(request, cancellationToken);
            try
            {
                return read(JsonSerializer.Deserialize<TReply>(reply, ReplyJson) ?? throw new JsonException("Reply was JSON null."));
            }
            catch (JsonException) when (attempt < MaxAttempts)
            {
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"Claude's {stage} reply couldn't be read after {MaxAttempts} tries: {ex.Message}", ex);
            }
        }
    }

    private static void AppendNumberedProfileWithoutContact(StringBuilder message, ProfileData profile)
    {
        var indexed = new
        {
            profile.Summary,
            profile.Skills,
            Roles = profile.Roles.Select((role, index) => new
            {
                Index = index,
                role.Title,
                role.Company,
                role.StartDate,
                role.EndDate,
                Bullets = role.Bullets.Select((text, i) => new { Index = i, Text = text }),
            }),
            Projects = profile.Projects.Select((project, index) => new { Index = index, project.Name, project.Subheading, project.Organization, project.Description, project.Technologies }),
            Certifications = profile.Certifications.Select((text, index) => new { Index = index, Text = text }),
            Achievements = profile.Achievements.Select((text, index) => new { Index = index, Text = text }),
            profile.Activities,
            profile.Education,
            profile.Languages,
            profile.OtherFacts,
        };
        message.AppendLine("<profile>");
        message.AppendLine(JsonSerializer.Serialize(indexed, PromptJson));
        message.AppendLine("</profile>");
    }

    private sealed record VerifyReply(List<UnsupportedClaim> Unsupported);

    private sealed record UnsupportedClaim(string Claim, string Reason);
}
