using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.Storage.SQLite;
using LeaveNow.Api.Endpoints;
using LeaveNow.Api.Security;
using LeaveNow.Infrastructure;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "data"));

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.PostConfigure<StorageOptions>(options =>
    options.DataDirectory = Path.GetFullPath(options.DataDirectory, builder.Environment.ContentRootPath));

builder.Services.AddHangfire(config => config
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSQLiteStorage(builder.Configuration.GetConnectionString("Hangfire")));

// General work (scoring, tailoring, Telegram) runs on several workers.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "general";
    options.Queues = ["default"];
});
// Browser work (scraping, applying) shares one Chrome profile, so exactly one runs at a time.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "browser";
    options.Queues = ["browser"];
    options.WorkerCount = 1;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>().Database.Migrate();
}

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

app.Run();

/// <summary>Exposed for WebApplicationFactory in LeaveNow.Api.Tests.</summary>
public partial class Program;
