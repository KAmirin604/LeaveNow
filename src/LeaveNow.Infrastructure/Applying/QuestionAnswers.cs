using LeaveNow.Core.Applying;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Applying;

/// <summary>Answering a form question, from Telegram or the dashboard (milestone 6 decisions 2 and 7).</summary>
public static class QuestionAnswers
{
    /// <summary>
    /// Closes the question and stores the answer in the answer bank under its normalised question, replacing an older
    /// answer that didn't fit the form. Open questions asked the same thing for other jobs are closed with it, so those
    /// jobs aren't held back. Returns the answer as stored, or null and changes nothing when the question is already
    /// answered or the answer isn't one of its options.
    /// </summary>
    public static async Task<string?> AnswerAsync(
        LeaveNowDbContext db, PendingQuestion question, string text, AnswerSource source, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (question.Accept(text, now) is not { } answer)
        {
            return null;
        }

        var normalized = QuestionNormalizer.Normalize(question.Question);
        var entry = await db.AnswerBank.SingleOrDefaultAsync(a => a.NormalizedQuestion == normalized, cancellationToken);
        if (entry is null)
        {
            entry = new AnswerBankEntry { CreatedAt = now };
            entry.SetQuestion(question.Question);
            db.AnswerBank.Add(entry);
        }

        entry.Answer = answer;
        entry.Source = source;

        var others = await db.PendingQuestions.Where(q => q.Answer == null && q.Id != question.Id).ToListAsync(cancellationToken);
        foreach (var other in others.Where(q => QuestionNormalizer.Normalize(q.Question) == normalized))
        {
            other.Accept(answer, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return answer;
    }
}
