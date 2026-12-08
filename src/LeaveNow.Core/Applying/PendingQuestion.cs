namespace LeaveNow.Core.Applying;

/// <summary>
/// A required form question nobody knew the answer to (design §5, milestone 6 decision 2). It is asked on Telegram and
/// in the dashboard; once answered, the answer goes into the answer bank and the job is tried again from the start.
/// </summary>
public class PendingQuestion
{
    public int Id { get; set; }
    public int JobPostingId { get; set; }
    public string Question { get; set; } = "";
    public FieldKind Kind { get; set; }
    /// <summary>The answers a choice question accepts; empty for a text question.</summary>
    public List<string> Options { get; set; } = [];
    /// <summary>The Telegram message that asked it, so a reply to it answers it. Null until sent.</summary>
    public int? TelegramMessageId { get; set; }
    /// <summary>When it last went to Telegram; a reminder re-sends it once this is old enough.</summary>
    public DateTimeOffset? SentAt { get; set; }
    public string? Answer { get; private set; }
    public DateTimeOffset AskedAt { get; set; }
    public DateTimeOffset? AnsweredAt { get; private set; }

    public bool IsOpen => Answer is null;

    public bool IsChoice => Options.Count > 0;

    /// <summary>The next Telegram flush sends it again, at the bottom of the chat; replies to the old message no longer count.</summary>
    public void Resend() => TelegramMessageId = null;

    public static PendingQuestion Ask(int jobId, FormField field, DateTimeOffset now) => new()
    {
        JobPostingId = jobId,
        Question = field.Label.Trim(),
        Kind = field.Kind,
        Options = field.IsChoice ? [.. field.Choices] : [],
        AskedAt = now,
    };

    /// <summary>
    /// Records the answer and returns it as stored: a choice question's option in its own spelling. Returns null and
    /// changes nothing when the question is already answered, the answer is blank, or it isn't one of the options.
    /// </summary>
    public string? Accept(string text, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            return null;
        }

        var field = new FormField { Id = "", Label = Question, Kind = Kind, Options = Options };
        if (AnswerResolver.Fit(field, text) is not { } answer)
        {
            return null;
        }

        Answer = answer;
        AnsweredAt = now;
        return answer;
    }
}
