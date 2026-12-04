using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.PostgreSql;
using LeaveNow.Api.Endpoints;
using LeaveNow.Api.Security;
using LeaveNow.Infrastructure;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.PostConfigure<StorageOptions>(options =>
    options.DataDirectory = Path.GetFullPath(options.DataDirectory, builder.Environment.ContentRootPath));

builder.Services.AddHangfire((services, config) => config
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseFilter(services.GetRequiredService<ScoringFailureFilter>())
    .UsePostgreSqlStorage(
        options => options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("LeaveNow")),
        new PostgreSqlStorageOptions
        {
            SchemaName = "hangfire",
            // Workers wake on LISTEN/NOTIFY instead of polling every 15 s, so Scan now and the login window start at once.
            EnableLongPolling = true,
            // A scan can outlast the 30-minute invisibility timeout; keep the job claimed while it runs so no second worker takes it.
            UseSlidingInvisibilityTimeout = true,
        }));

// General work (scoring, tailoring, Telegram) runs on several workers.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "general";
    options.Queues = ["default"];
});
// Browser work (scanning, applying, the login window, page captures) shares one Chrome profile, so exactly one runs at a time.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "browser";
    options.Queues = [BrowserQueue.Name];
    options.WorkerCount = 1;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
    db.Database.Migrate();
    // Picks up jobs approved while the app was down, or whose tailoring crashed or ran out of retries.
    await TailoringJobs.EnqueueApprovedAsync(db, scope.ServiceProvider.GetRequiredService<IBackgroundJobClient>(), CancellationToken.None);
}

TelegramJobs.Register(app.Services.GetRequiredService<IRecurringJobManager>());
ApplyJobs.Register(app.Services.GetRequiredService<IRecurringJobManager>());
DiscoveryJobs.Register(
    app.Services.GetRequiredService<IRecurringJobManager>(),
    app.Services.GetRequiredService<IOptions<DiscoveryOptions>>().Value.AutoScan);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Hangfire's default authorization only allows requests from this PC.
app.MapHangfireDashboard("/hangfire");

var api = app.MapGroup("/api").AddEndpointFilter<RequireAppHeaderFilter>();

api.MapGet("/health", async (LeaveNowDbContext db) =>
    Results.Ok(new { status = "ok", database = await db.Database.CanConnectAsync() ? "ok" : "unreachable" }));

api.MapProfileEndpoints();
api.MapPreferencesEndpoints();
api.MapSavedSearchEndpoints();
api.MapAnswerBankEndpoints();
api.MapJobEndpoints();
api.MapDiscoveryEndpoints();
api.MapSiteEndpoints();
api.MapTelegramEndpoints();
api.MapApplyingEndpoints();
if (app.Environment.IsDevelopment())
{
    api.MapCaptureEndpoints();
}

app.Run();

/// <summary>Exposed for WebApplicationFactory in LeaveNow.Api.Tests.</summary>
public partial class Program;
