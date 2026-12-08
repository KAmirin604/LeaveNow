using System.Globalization;
using System.Text;

namespace LeaveNow.Core.Notifications;

/// <summary>An option button on a form question (design §6): <c>ans:{questionId}:{optionIndex}</c>.</summary>
public sealed record AnswerCallback(int QuestionId, int OptionIndex)
{
    public override string ToString() =>
        $"ans:{QuestionId.ToString(CultureInfo.InvariantCulture)}:{OptionIndex.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Null for anything else, so a forged or broken callback is ignored rather than thrown on.</summary>
    public static AnswerCallback? Parse(string? data) =>
        data?.Split(':') is ["ans", var question, var option]
        && int.TryParse(question, NumberStyles.None, CultureInfo.InvariantCulture, out var questionId) && questionId > 0
        && int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out var optionIndex)
            ? new AnswerCallback(questionId, optionIndex)
            : null;
}

/// <summary>
/// A form question nobody knew (milestone 6 decision 7). A choice question gets one button per option; a text question
/// is answered by replying to the message, and so is a multi-select one, whose reply lists every option that applies.
/// </summary>
public sealed record QuestionMessage(int QuestionId, int JobId, string Title, string Company, string Question, IReadOnlyList<string> Options, bool MultiSelect = false)
{
    private const int FieldLength = 300;

    /// <summary>The buttons while the question is open: one per option, none for a text or multi-select question.</summary>
    public IReadOnlyList<(string Label, AnswerCallback Data)> Buttons => MultiSelect
        ? []
        : Options.Select((option, index) => (MessageHtml.Cut(option, 60), new AnswerCallback(QuestionId, index))).ToList();

    /// <summary>Gives up on the job instead of answering, so it stops holding the queue.</summary>
    public CallbackData Drop => new(JobChoice.Drop, JobId);

    /// <param name="answer">Shown instead of the instructions once the question is answered.</param>
    public string ToHtml(string? answer = null)
    {
        var text = new StringBuilder();
        text.Append("<b>Question from ").Append(Field(Title)).Append("</b>\n").Append(Field(Company)).Append("\n\n");
        text.Append(Field(Question));
        if (answer is not null)
        {
            text.Append("\n\n<b>Answered:</b> ").Append(Field(answer));
        }
        else if (MultiSelect)
        {
            text.Append("\n\nOptions:");
            foreach (var option in Options)
            {
                text.Append("\n- ").Append(Field(option));
            }

            text.Append("\n\nReply to this message with every option that applies, one per line. They're saved to your answer bank and LeaveNow tries this job again. Tap Drop to give up on this job.");
        }
        else
        {
            text.Append(Options.Count > 0
                ? "\n\nTap the answer. It's saved to your answer bank and LeaveNow tries this job again. Tap Drop to give up on this job."
                : "\n\nReply to this message with the answer. It's saved to your answer bank and LeaveNow tries this job again. Tap Drop to give up on this job.");
        }

        return text.ToString();
    }

    private static string Field(string value) => MessageHtml.Escape(MessageHtml.Cut(value, FieldLength));
}
