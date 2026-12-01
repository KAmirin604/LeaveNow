using LeaveNow.Core.Discovery;

namespace LeaveNow.Infrastructure.Options;

public class DiscoveryOptions
{
    public const string Section = "Discovery";

    /// <summary>Scan on a 2-4 hour schedule. Tests and verification runs turn it off and scan only on request.</summary>
    public bool AutoScan { get; set; } = true;
    /// <summary>A JSON file of canned sites (see <c>FixtureJobSite</c>). When set, these replace the real site adapters. Verification runs only.</summary>
    public string? FixtureFile { get; set; }
    public DiscoveryPolicy Policy { get; set; } = new();
}
