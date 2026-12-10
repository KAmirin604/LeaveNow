namespace LeaveNow.Core.Notifications;

/// <summary>Tells the user about jobs and problems away from the dashboard (design §3). Telegram implements it.</summary>
public interface INotifier
{
    /// <summary>False until the bot token and the chat ID are set. Nothing can be sent until then.</summary>
    bool IsConfigured { get; }

    /// <summary>Sends the alert with its GO, NO GO and Later buttons.</summary>
    Task SendJobAlertAsync(JobAlert alert, CancellationToken cancellationToken);

    /// <summary>Sends the tailored PDF with its caption and its Cancel or Retry button. Returns the message's ID.</summary>
    Task<int> SendTailoredResumeAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken);

    /// <summary>Puts <paramref name="outcome"/> on top of a sent resume message and takes its button away.</summary>
    Task MarkResumeFinishedAsync(int messageId, TailoredResumeMessage message, string outcome, CancellationToken cancellationToken);

    /// <summary>Sends the cover letter PDF that goes with the tailored resume.</summary>
    Task SendCoverLetterAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken);

    /// <summary>Sends a form question with its option buttons. Returns the message's ID, so a reply to it can be matched.</summary>
    Task<int> SendQuestionAsync(QuestionMessage message, CancellationToken cancellationToken);

    /// <summary>Sends Applied, Failed or Dry run done, with the screenshot when there is one.</summary>
    Task SendApplyResultAsync(ApplyResultMessage message, byte[]? screenshot, CancellationToken cancellationToken);

    /// <summary>Sends Apply yourself: the link and the tailored PDF with its I applied button.</summary>
    Task SendApplyYourselfAsync(ApplyResultMessage message, byte[] pdf, CancellationToken cancellationToken);

    /// <summary>Sends plain text, such as a paused site or failing Claude calls, with a Solve it now button when there is one.</summary>
    Task SendNoticeAsync(string text, SolveCaptchaCallback? button, CancellationToken cancellationToken);
}
