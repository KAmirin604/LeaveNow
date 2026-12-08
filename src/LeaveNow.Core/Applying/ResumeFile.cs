using System.Text.RegularExpressions;

namespace LeaveNow.Core.Applying;

/// <summary>
/// The tailored PDF for one job and the name it is uploaded under (milestone 6b decision 5): "First_Last_Resume.pdf"
/// from the Profile's name rather than "{jobId}.pdf", because the employer sees the file name.
/// </summary>
/// <param name="CoverLetter">The cover letter to write into a form that offers one, or null to leave it out.</param>
public sealed partial record ResumeFile(string Path, string UploadName, string? CoverLetter = null)
{
    /// <summary>Both sites refuse larger files.</summary>
    public const long MaxBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> NameConnectors = new(StringComparer.OrdinalIgnoreCase) { "bin", "binti", "binte", "bte" };

    public static ResumeFile For(string path, string fullName, string? coverLetter = null)
    {
        var words = NameWord().Matches(fullName).Select(match => match.Value).Where(word => !NameConnectors.Contains(word)).ToList();
        var name = words.Count switch
        {
            0 => "",
            1 => words[0] + "_",
            _ => $"{words[0]}_{words[^1]}_",
        };
        return new ResumeFile(path, $"{name}Resume.pdf", coverLetter);
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex NameWord();
}
