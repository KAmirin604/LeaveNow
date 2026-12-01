using System.Text.Json.Serialization;
using LeaveNow.Core.Validation;

namespace LeaveNow.Core.Settings;

public class AnswerBankEntry
{
    public int Id { get; set; }

    // Set only through SetQuestion so the two never disagree; [JsonInclude] lets API clients deserialize them.
    [JsonInclude]
    public string Question { get; private set; } = "";

    /// <summary>Unique. See <see cref="QuestionNormalizer"/>.</summary>
    [JsonInclude]
    public string NormalizedQuestion { get; private set; } = "";
    public string Answer { get; set; } = "";
    public AnswerSource Source { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    public void SetQuestion(string question)
    {
        Question = question.Trim();
        NormalizedQuestion = QuestionNormalizer.Normalize(question);
    }

    public static ValidationErrors Validate(string question, string answer)
    {
        var errors = new ValidationErrors();
        if (QuestionNormalizer.Normalize(question).Length == 0)
        {
            errors.Add("question", "Enter the question.");
        }
        if (string.IsNullOrWhiteSpace(answer))
        {
            errors.Add("answer", "Enter the answer.");
        }
        return errors;
    }
}
