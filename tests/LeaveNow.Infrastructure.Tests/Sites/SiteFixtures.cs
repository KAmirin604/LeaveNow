namespace LeaveNow.Infrastructure.Tests.Sites;

public static class SiteFixtures
{
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Sites", "Fixtures");

    public static IEnumerable<string> All => System.IO.Directory.EnumerateFiles(Directory, "*.html", SearchOption.AllDirectories);

    public static string Read(string site, string name) => File.ReadAllText(Path.Combine(Directory, site, name + ".html"));
}
