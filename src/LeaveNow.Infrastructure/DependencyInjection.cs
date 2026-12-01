using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Claude;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Resumes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Infrastructure;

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

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClaudeJsonClient, AnthropicJsonClient>();
        services.AddSingleton<IResumeParser, ClaudeResumeParser>();
        services.AddSingleton<ResumeFileStore>();
        services.AddScoped<IBrowserSession, BrowserSession>();

        // Free for individuals and companies under USD 1M revenue: https://www.questpdf.com/license/
        QuestPDF.Settings.License = LicenseType.Community;

        return services;
    }
}
