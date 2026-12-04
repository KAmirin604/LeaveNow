using LeaveNow.Core.Discovery;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Sites;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Claude;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Resumes;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuestPDF.Infrastructure;
using Telegram.Bot;

namespace LeaveNow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<LeaveNowDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("LeaveNow")));

        services.Configure<ClaudeOptions>(configuration.GetSection(ClaudeOptions.Section));
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.Section));
        services.Configure<PipelineOptions>(configuration.GetSection(PipelineOptions.Section));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.Section));
        services.Configure<BrowserOptions>(configuration.GetSection(BrowserOptions.Section));
        services.Configure<DiscoveryOptions>(configuration.GetSection(DiscoveryOptions.Section));
        services.Configure<CaptureOptions>(configuration.GetSection(CaptureOptions.Section));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClaudeJsonClient, AnthropicJsonClient>();
        services.AddSingleton<IResumeParser, ClaudeResumeParser>();
        services.AddSingleton<ResumeFileStore>();
        services.AddSingleton<IResumeRenderer, QuestPdfResumeRenderer>();
        services.AddScoped<IBrowserSession, BrowserSession>();

        // A fixture file replaces the real sites, so a verification run never reaches LinkedIn or JobStreet.
        var fixtureFile = configuration[$"{DiscoveryOptions.Section}:{nameof(DiscoveryOptions.FixtureFile)}"];
        if (!string.IsNullOrWhiteSpace(fixtureFile))
        {
            foreach (var (source, fixture) in FixtureJobSite.LoadFile(fixtureFile))
            {
                services.AddSingleton<IJobSite>(provider => new FixtureJobSite(source, fixture, provider.GetService<ILogger<FixtureJobSite>>()));
            }
        }
        else
        {
            // Scoped like the browser session they read through.
            services.AddScoped<IJobSite, LinkedInSite>();
            services.AddScoped<IJobSite, JobStreetSite>();
        }

        // Likewise recorded scores and a copying tailor replace Claude, so a verification run never spends Claude credit.
        var scoreFixtureFile = configuration[$"{ClaudeOptions.Section}:{nameof(ClaudeOptions.FixtureFile)}"];
        if (!string.IsNullOrWhiteSpace(scoreFixtureFile))
        {
            services.AddSingleton<IJobScorer>(FixtureJobScorer.LoadFile(scoreFixtureFile));
            services.AddSingleton<IResumeTailor, FixtureResumeTailor>();
        }
        else
        {
            services.AddSingleton<IJobScorer, ClaudeJobScorer>();
            services.AddSingleton<IResumeTailor, ClaudeResumeTailor>();
        }

        services.AddSingleton<IRandom, SystemRandom>();
        services.AddSingleton<IDelay, TaskDelay>();
        services.AddScoped<DiscoveryRunner>();
        services.AddScoped<DiscoveryJobs>();
        services.AddScoped<ScoringJobs>();
        services.AddScoped<TailoringJobs>();
        services.AddScoped<ApplyJobs>();
        services.AddScoped<BrowserJobs>();
        services.AddSingleton<CaptureStore>();
        services.AddSingleton<FormWalk>();
        services.AddScoped<CaptureJobs>();

        // TelegramBotClient refuses an empty token, so without one there is no client and the notifier sends nothing.
        var botToken = configuration[$"{TelegramOptions.Section}:{nameof(TelegramOptions.BotToken)}"];
        if (!string.IsNullOrWhiteSpace(botToken))
        {
            services.AddSingleton<ITelegramBotClient>(new TelegramBotClient(botToken));
            services.AddScoped<TelegramUpdateHandler>();
            services.AddHostedService<TelegramBotService>();
        }

        services.AddSingleton<INotifier, TelegramNotifier>();
        services.AddScoped<TelegramJobs>();
        services.AddSingleton<ScoringFailureFilter>();

        // Free for individuals and companies under USD 1M revenue: https://www.questpdf.com/license/
        QuestPDF.Settings.License = LicenseType.Community;

        return services;
    }
}
