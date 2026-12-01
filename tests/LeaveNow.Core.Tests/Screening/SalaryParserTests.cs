using LeaveNow.Core.Screening;

namespace LeaveNow.Core.Tests.Screening;

public class SalaryParserTests
{
    [Theory]
    [InlineData("MYR 8,000 - 10,000 per month", "MYR", 8000, 10000)]
    [InlineData("RM8k-10k", "MYR", 8000, 10000)]
    [InlineData("RM 120,000 per year", "MYR", 10000, 10000)]
    [InlineData("RM 96,000 - 120,000 annually", "MYR", 8000, 10000)]
    [InlineData("RM 5,500 – RM 7,000 per month", "MYR", 5500, 7000)]
    [InlineData("Up to RM 9,000", "MYR", 9000, 9000)]
    [InlineData("From MYR 7.5k /mth", "MYR", 7500, 7500)]
    [InlineData("USD 4,000 - 5,000 a month", "USD", 4000, 5000)]
    [InlineData("8,000 - 9,000", "MYR", 8000, 9000)]
    public void Reads_a_monthly_range_from_common_salary_formats(string text, string currency, int min, int max)
    {
        Assert.Equal(new SalaryRange(currency, min, max), SalaryParser.ParseMonthly(text, "MYR"));
    }

    [Theory]
    [InlineData("RM 25 per hour")]
    [InlineData("RM 300 daily")]
    [InlineData("Competitive")]
    [InlineData("")]
    public void Returns_null_when_the_salary_is_unclear(string text)
    {
        Assert.Null(SalaryParser.ParseMonthly(text, "MYR"));
    }
}
