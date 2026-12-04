namespace LeaveNow.Core.Notifications;

/// <summary>Tells the user about jobs and problems away from the dashboard (design §3). Telegram implements it.</summary>
public interface INotifier
{
    /// <summary>False until the bot token and the chat ID are set. Nothing can be sent until then.</summary>
    bool IsConfigured { get; }

    /// <summary>Sends the alert with its GO, NO GO and Later buttons.</summary>
    Task SendJobAlertAsync(JobAlert alert, CancellationToken cancellationToken);

    /// <summary>Sends the tailored PDF with its caption and its Cancel or Retry button.</summary>
    Task SendTailoredResumeAsync(TailoredResumeMessage message, byte[] pdf, CancellationToken cancellationToken);

    /// <summary>Sends plain text, such as a paused site or failing Claude calls.</summary>
    Task SendNoticeAsync(string text, CancellationToken cancellationToken);
}
