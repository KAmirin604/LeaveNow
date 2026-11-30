using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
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
            options.UseSqlite(configuration.GetConnectionString("LeaveNow")));

        services.Configure<ClaudeOptions>(configuration.GetSection(ClaudeOptions.Section));
        services.Configure<TelegramOptions>(configuration.GetSection(TelegramOptions.Section));
        services.Configure<PipelineOptions>(configuration.GetSection(PipelineOptions.Section));

        // Free for individuals and companies under USD 1M revenue: https://www.questpdf.com/license/
        QuestPDF.Settings.License = LicenseType.Community;

        return services;
    }
}
