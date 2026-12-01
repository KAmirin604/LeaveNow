using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Tests.Jobs;

public class JobDedupeTests
{
    [Theory]
    [InlineData("Senior .NET Developer", "Acme Sdn Bhd", "SENIOR .NET DEVELOPER ", "ACME (M) SDN. BHD.")]
    [InlineData("Backend Engineer (C#)", "Globex Berhad", "Backend Engineer - C#", "Globex")]
    [InlineData("Data Analyst", "Initech Pte. Ltd.", "Data  Analyst", "initech")]
    public void The_same_job_formatted_differently_gets_the_same_key(string title1, string company1, string title2, string company2)
    {
        Assert.Equal(JobDedupe.Key(title1, company1), JobDedupe.Key(title2, company2));
    }

    [Fact]
    public void Different_titles_at_the_same_company_get_different_keys()
    {
        Assert.NotEqual(JobDedupe.Key("Senior .NET Developer", "Acme"), JobDedupe.Key("Junior .NET Developer", "Acme"));
    }

    [Fact]
    public void Key_is_title_and_company_separated_by_a_bar()
    {
        Assert.Equal("software engineer c#|globex", JobDedupe.Key("Software Engineer (C#)", "Globex Berhad"));
    }

    [Theory]
    [InlineData("Acme Sdn. Bhd.", "acme")]
    [InlineData("ACME (M) SDN BHD", "acme")]
    [InlineData("Globex Berhad", "globex")]
    [InlineData("Inc", "inc")]
    public void Company_key_drops_legal_suffixes_but_never_the_last_word(string company, string expected)
    {
        Assert.Equal(expected, JobDedupe.CompanyKey(company));
    }
}
