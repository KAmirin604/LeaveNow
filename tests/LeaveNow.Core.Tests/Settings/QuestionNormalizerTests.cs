using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Settings;

public class QuestionNormalizerTests
{
    [Theory]
    [InlineData("What is your notice period?*", "what is your notice period")]
    [InlineData("  Expected   Salary (MYR) ", "expected salary myr")]
    [InlineData("Phone number (optional)", "phone number")]
    [InlineData("Email (Required)", "email")]
    [InlineData("Years of experience with C#?", "years of experience with c#")]
    [InlineData("Do you know C++ / Go?", "do you know c++ go")]
    public void Normalizes_case_punctuation_markers_and_spacing(string input, string expected)
    {
        Assert.Equal(expected, QuestionNormalizer.Normalize(input));
    }

    [Fact]
    public void Same_question_with_different_formatting_normalizes_identically()
    {
        Assert.Equal(
            QuestionNormalizer.Normalize("Notice Period?"),
            QuestionNormalizer.Normalize("notice period *"));
    }
}
