namespace LeaveNow.Core.Profiles;

/// <summary>Single row (Id = 1).</summary>
public class UserProfile
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public ProfileData Data { get; set; } = new();
    /// <summary>Absolute path of the last uploaded resume PDF, or null if the profile was typed in by hand.</summary>
    public string? OriginalResumePath { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
