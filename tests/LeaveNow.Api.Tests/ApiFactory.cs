using LeaveNow.Api.Security;
using LeaveNow.Core.Profiles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LeaveNow.Api.Tests;

/// <summary>The real API on a throwaway temp folder, with the resume parser faked.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string DataDirectory { get; } = Directory.CreateTempSubdirectory("leavenow-tests-").FullName;

    public FakeResumeParser ResumeParser { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:LeaveNow", $"Data Source={Path.Combine(DataDirectory, "leavenow.db")}");
        builder.UseSetting("ConnectionStrings:Hangfire", Path.Combine(DataDirectory, "hangfire.db"));
        builder.UseSetting("Storage:DataDirectory", DataDirectory);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IResumeParser>();
            services.AddSingleton<IResumeParser>(ResumeParser);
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
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Hangfire can hold its database file briefly after shutdown; the OS cleans the temp folder.
        }
    }
}
