using LeaveNow.Core.Text;

namespace LeaveNow.Core.Tests.Text;

public class WordTextTests
{
    [Theory]
    [InlineData("  C# / .NET Developer!! ", "c# net developer")]
    [InlineData("Sdn. Bhd.", "sdn bhd")]
    [InlineData("", "")]
    public void Normalizes_case_punctuation_and_spacing(string input, string expected)
    {
        Assert.Equal(expected, WordText.Normalize(input));
    }

    [Theory]
    [InlineData("Senior Intern Coordinator", "intern", true)]
    [InlineData("International sales", "intern", false)]
    [InlineData("Must speak Mandarin.", "MANDARIN", true)]
    [InlineData("Work with C++ daily", "c++", true)]
    [InlineData("anything", "", false)]
    public void Matches_whole_words_only(string text, string phrase, bool expected)
    {
        Assert.Equal(expected, WordText.ContainsPhrase(text, phrase));
    }
}
