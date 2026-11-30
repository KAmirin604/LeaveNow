using Hangfire;
using Hangfire.Storage.SQLite;
using LeaveNow.Infrastructure;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "data"));

builder.Services.AddOpenApi();
builder.Services.AddInfrastructure(builder.Configuration);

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

app.MapGet("/api/health", async (LeaveNowDbContext db) =>
    Results.Ok(new { status = "ok", database = await db.Database.CanConnectAsync() ? "ok" : "unreachable" }));

app.Run();
