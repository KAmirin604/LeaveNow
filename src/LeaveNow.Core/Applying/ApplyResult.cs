namespace LeaveNow.Core.Applying;

/// <summary>How a site's apply form ended. A problem on the page is thrown instead, as when reading pages.</summary>
public abstract record ApplyResult
{
    private ApplyResult()
    {
    }

    public sealed record Submitted(byte[] Screenshot) : ApplyResult;

    /// <summary>Dry run: every step was filled and the form was left before Submit (design §8).</summary>
    public sealed record StoppedBeforeSubmit(byte[] Screenshot) : ApplyResult;

    /// <summary>
    /// Submit was pressed but the site's success state never showed (decision 4). The application may have gone through,
    /// so it is never submitted again by itself: the user checks the site.
    /// </summary>
    public sealed record Unconfirmed(byte[]? Screenshot, string Reason) : ApplyResult;

    /// <summary>These required fields had no answer, so the form was closed unsent (decision 2).</summary>
    public sealed record NeedsAnswers(IReadOnlyList<FormField> Fields) : ApplyResult;

    /// <summary>The apply button leads to another website (decision 6).</summary>
    public sealed record OffSite : ApplyResult;
}
