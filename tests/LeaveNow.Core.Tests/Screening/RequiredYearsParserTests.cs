using LeaveNow.Core.Screening;

namespace LeaveNow.Core.Tests.Screening;

public class RequiredYearsParserTests
{
    [Theory]
    [InlineData("3+ years of experience in C#", 3)]
    [InlineData("At least 5 years experience with React", 5)]
    [InlineData("5-7 years of relevant experience", 5)]
    [InlineData("5 – 8 years of experience", 5)]
    [InlineData("Minimum 3 yrs working experience. Degree in CS.", 3)]
    [InlineData("Candidate must possess at least 2 years of working experience in the related field. 1 year contract.", 2)]
    [InlineData("Requires 3+ years of C# experience and 6 years total experience", 6)]
    [InlineData("Sekurang-kurangnya 4 tahun pengalaman", 4)]
    [InlineData("Established for 20 years, we are a leading firm.", null)]
    [InlineData("This is a 1 year contract role.", null)]
    [InlineData("Over 25 years of experience serving clients", null)]
    [InlineData("Fresh graduates are welcome to apply", null)]
    public void Finds_the_minimum_years_of_experience_asked_for(string description, int? expected)
    {
        Assert.Equal(expected, RequiredYearsParser.Parse(description));
    }
}
