using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Settings;

public class AnswerBankEntryTests
{
    [Fact]
    public void SetQuestion_stores_trimmed_text_and_normalized_form()
    {
        var entry = new AnswerBankEntry();
        entry.SetQuestion("  Notice period?* ");

        Assert.Equal("Notice period?*", entry.Question);
        Assert.Equal("notice period", entry.NormalizedQuestion);
    }

    [Theory]
    [InlineData("", "1 month", "question")]
    [InlineData("?!", "1 month", "question")]
    [InlineData("Notice period", " ", "answer")]
    public void Validate_requires_a_real_question_and_an_answer(string question, string answer, string field)
    {
        Assert.Contains(field, AnswerBankEntry.Validate(question, answer).Keys);
    }
}
