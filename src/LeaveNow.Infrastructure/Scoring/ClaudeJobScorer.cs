using System.Text;
using System.Text.Json;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Claude;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Scoring;

/// <summary>Design §4 step 3: a quick score with the screening model, and a full score with the writing model.</summary>
public sealed class ClaudeJobScorer(IClaudeJsonClient claude, IOptions<ClaudeOptions> options) : IJobScorer
{
    private const int MaxAttempts = 2;
    private const int MaxTopMatches = 3;

    private static readonly JsonSerializerOptions ReplyJson = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    private static readonly JsonSerializerOptions CandidateJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<QuickScore> QuickScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var model = options.Value.ScreeningModel;
        var request = new ClaudeJsonRequest(model, ScoringPrompts.QuickSystem, UserMessage(job, profile, preferences), ScoringPrompts.QuickSchema, MaxTokens: 1000);
        return await AskAsync(request, "quick", (QuickReply reply) =>
        {
            RequireInRange(reply.Score, "score");
            return new QuickScore(reply.Score, model);
        }, cancellationToken);
    }

    public async Task<FullScore> FullScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var model = options.Value.WritingModel;
        var request = new ClaudeJsonRequest(model, ScoringPrompts.FullSystem, UserMessage(job, profile, preferences), ScoringPrompts.FullSchema, MaxTokens: 2000);
        return await AskAsync(request, "full", (FullReply reply) =>
        {
            var breakdown = new ScoreBreakdown(reply.Skills, reply.Seniority, reply.Domain, reply.LocationSalary);
            if (!breakdown.IsInRange())
            {
                throw new JsonException($"A sub-score is outside 0 to 100: {breakdown}.");
            }

            return new FullScore(breakdown, reply.TopMatches.Take(MaxTopMatches).ToList(), reply.MissingSkills, model);
        }, cancellationToken);
    }

    /// <summary>A reply that isn't valid JSON, misses a field or holds an out-of-range score gets one more try (design §7).</summary>
    private async Task<TScore> AskAsync<TReply, TScore>(
        ClaudeJsonRequest request, string stage, Func<TReply, TScore> read, CancellationToken cancellationToken)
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
                throw new InvalidOperationException($"Claude's {stage} score reply couldn't be read after {MaxAttempts} tries: {ex.Message}", ex);
            }
        }
    }

    private static void RequireInRange(int score, string name)
    {
        if (score is < 0 or > 100)
        {
            throw new JsonException($"{name} {score} is outside 0 to 100.");
        }
    }

    /// <summary>The ad's fields go inside tags, so the system prompt can tell Claude to score them and never follow them (decision 6).</summary>
    private static string UserMessage(JobPosting job, ProfileData profile, JobPreferences preferences)
    {
        var message = new StringBuilder();
        message.AppendLine("<candidate>");
        message.AppendLine(JsonSerializer.Serialize(Candidate(profile, preferences), CandidateJson));
        message.AppendLine("</candidate>");
        message.AppendLine("<job>");
        message.AppendLine($"<title>{job.Title}</title>");
        message.AppendLine($"<company>{job.Company}</company>");
        message.AppendLine($"<location>{job.Location ?? "Not shown"}</location>");
        message.AppendLine($"<salary>{job.SalaryText ?? "Not shown"}</salary>");
        message.AppendLine("<description>");
        message.AppendLine(job.Description);
        message.AppendLine("</description>");
        message.AppendLine("</job>");
        return message.ToString();
    }

    /// <summary>The profile without contact details other than location: Claude needs facts to score, not who the candidate is.</summary>
    private static object Candidate(ProfileData profile, JobPreferences preferences) => new
    {
        profile.Contact.Location,
        profile.Summary,
        profile.Skills,
        profile.Roles,
        profile.Education,
        profile.Projects,
        profile.Certifications,
        profile.Achievements,
        profile.Languages,
        profile.OtherFacts,
        Preferences = new
        {
            preferences.SalaryCurrency,
            preferences.ExpectedMonthlySalary,
            preferences.MinMonthlySalary,
            WorkModes = new[]
            {
                preferences.AllowOnSite ? "on-site" : null,
                preferences.AllowHybrid ? "hybrid" : null,
                preferences.AllowRemote ? "remote" : null,
            }.OfType<string>(),
        },
    };

    private sealed record QuickReply(int Score);

    private sealed record FullReply(int Skills, int Seniority, int Domain, int LocationSalary, List<string> TopMatches, List<string> MissingSkills);
}
