using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Settings;

public class SavedSearchTests
{
    [Fact]
    public void Valid_search_has_no_errors()
    {
        Assert.True(new SavedSearch { Keywords = ".NET developer", Location = "Kuala Lumpur" }.Validate().IsValid);
    }

    [Fact]
    public void Requires_keywords()
    {
        var search = new SavedSearch { Keywords = "   " };
        search.Normalize();

        Assert.Contains("keywords", search.Validate().Keys);
    }

    [Fact]
    public void Requires_at_least_one_site()
    {
        var search = new SavedSearch { Keywords = "React", IncludeLinkedIn = false, IncludeJobStreet = false };

        Assert.Contains("sites", search.Validate().Keys);
    }

    [Fact]
    public void Normalize_trims_text()
    {
        var search = new SavedSearch { Keywords = "  React  ", Location = " Penang " };
        search.Normalize();

        Assert.Equal("React", search.Keywords);
        Assert.Equal("Penang", search.Location);
    }
}
