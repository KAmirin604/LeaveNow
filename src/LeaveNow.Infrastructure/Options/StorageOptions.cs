namespace LeaveNow.Infrastructure.Options;

public class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Root for local files (resumes, screenshots, logs). Relative paths are resolved against the API content root.</summary>
    public string DataDirectory { get; set; } = "data";
}
