namespace LeaveNow.Core.Profiles;

public interface IResumeParser
{
    /// <summary>Reads a resume PDF into structured data.</summary>
    /// <exception cref="ResumeParseException">The file can't be read or turned into a profile. The message is safe to show the user.</exception>
    Task<ProfileData> ParseAsync(byte[] pdf, CancellationToken cancellationToken);
}

/// <summary>A resume couldn't be parsed. <see cref="Exception.Message"/> is written for the user.</summary>
public sealed class ResumeParseException(string message, Exception? innerException = null)
    : Exception(message, innerException);
