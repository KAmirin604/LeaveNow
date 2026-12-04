using Hangfire;
using LeaveNow.Api.Security;
using LeaveNow.Core.Profiles;
using LeaveNow.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Telegram.Bot;

namespace LeaveNow.Api.Tests;

/// <summary>
/// The real API on its own fresh Postgres database and temp folder, with the resume parser and Telegram faked and automatic scans
/// off (a scan starting on its own would race the test). <paramref name="settings"/> overrides configuration keys.
/// </summary>
public sealed class ApiFactory(IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<Program>
{
    private readonly string _connectionString = TestPostgres.CreateDatabase();

    public string DataDirectory { get; } = Directory.CreateTempSubdirectory("leavenow-tests-").FullName;

    public FakeResumeParser ResumeParser { get; } = new();

    public RecordingJobClient Jobs { get; } = new();

    public FakeTelegramClient Telegram { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:LeaveNow", _connectionString);
        builder.UseSetting("Storage:DataDirectory", DataDirectory);
        builder.UseSetting("Discovery:AutoScan", "false");
        // A bot token in the user's own secrets must not leak into tests.
        builder.UseSetting("Telegram:BotToken", "");
        builder.UseSetting("Telegram:ChatId", "0");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IResumeParser>();
            services.AddSingleton<IResumeParser>(ResumeParser);
            services.RemoveAll<IBackgroundJobClient>();
            services.AddSingleton<IBackgroundJobClient>(Jobs);
        });

        // After the app's own registrations, so the real client is replaced only where the app registered one, and a
        // test still proves when it does.
        builder.ConfigureTestServices(services =>
        {
            if (services.Any(service => service.ServiceType == typeof(ITelegramBotClient)))
            {
                services.RemoveAll<ITelegramBotClient>();
                services.AddSingleton<ITelegramBotClient>(Telegram);
            }
        });
    }

    /// <summary>A client that sends the header the real frontend sends.</summary>
    public HttpClient CreateAppClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(RequireAppHeaderFilter.HeaderName, RequireAppHeaderFilter.HeaderValue);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        // WebApplicationFactory runs this more than once per instance, so both steps must tolerate a second run.
        TestPostgres.DropDatabase(_connectionString);
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}
