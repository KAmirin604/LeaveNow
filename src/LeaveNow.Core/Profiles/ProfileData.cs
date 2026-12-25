using LeaveNow.Core.Validation;

namespace LeaveNow.Core.Profiles;

/// <summary>
/// The user's resume as structured data. The single source of facts for scoring and tailoring:
/// nothing may appear in a tailored resume that isn't in here.
/// </summary>
public sealed record ProfileData
{
    public ContactInfo Contact { get; init; } = new();
    public string Summary { get; init; } = "";
    public List<Skill> Skills { get; init; } = [];
    public List<WorkRole> Roles { get; init; } = [];
    public List<EducationEntry> Education { get; init; } = [];
    public List<ProjectEntry> Projects { get; init; } = [];
    public List<string> Certifications { get; init; } = [];
    /// <summary>Awards, talks, open source and similar.</summary>
    public List<string> Achievements { get; init; } = [];
    /// <summary>One activity per entry, with optional supporting points on subsequent lines.</summary>
    public List<string> Activities { get; init; } = [];
    public List<LanguageEntry> Languages { get; init; } = [];
    /// <summary>Anything true that fits nowhere else. Tailoring may use it as a fact.</summary>
    public string OtherFacts { get; init; } = "";

    public ValidationErrors Validate()
    {
        var errors = new ValidationErrors();
        if (string.IsNullOrWhiteSpace(Contact.FullName))
        {
            errors.Add("contact.fullName", "Enter your full name.");
        }
        if (Contact.Email.Length > 0 && !Contact.Email.Contains('@'))
        {
            errors.Add("contact.email", "Enter a valid email address.");
        }
        for (var i = 0; i < Skills.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Skills[i].Name))
            {
                errors.Add($"skills[{i}].name", $"Skill {i + 1}: enter the name.");
            }
            if (Skills[i].Years is < 0 or > 60)
            {
                errors.Add($"skills[{i}].years", $"Skill {i + 1}: years must be between 0 and 60.");
            }
        }
        for (var i = 0; i < Roles.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Roles[i].Title))
            {
                errors.Add($"roles[{i}].title", $"Role {i + 1}: enter the job title.");
            }
            if (string.IsNullOrWhiteSpace(Roles[i].Company))
            {
                errors.Add($"roles[{i}].company", $"Role {i + 1}: enter the company.");
            }
        }
        for (var i = 0; i < Languages.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Languages[i].Language))
            {
                errors.Add($"languages[{i}].language", $"Language {i + 1}: enter the language.");
            }
        }
        return errors;
    }
}

public sealed record ContactInfo
{
    public string FullName { get; init; } = "";
    public string Email { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Location { get; init; } = "";
    public string LinkedInUrl { get; init; } = "";
    public string GitHubUrl { get; init; } = "";
}

public sealed record WorkRole
{
    public string Title { get; init; } = "";
    public string Company { get; init; } = "";
    public string Location { get; init; } = "";
    /// <summary>"YYYY-MM", or "YYYY" when only the year is known.</summary>
    public string StartDate { get; init; } = "";
    /// <summary>"YYYY-MM", "YYYY", or "Present".</summary>
    public string EndDate { get; init; } = "";
    public List<string> Bullets { get; init; } = [];
}

public sealed record EducationEntry
{
    public string Institution { get; init; } = "";
    public string Qualification { get; init; } = "";
    public string Cgpa { get; init; } = "";
    public string StartDate { get; init; } = "";
    public string EndDate { get; init; } = "";
    public string Details { get; init; } = "";
}

public sealed record ProjectEntry
{
    public string Subheading { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The employer it was delivered for, such as "KLK OLEO"; empty for a personal project.</summary>
    public string Organization { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Technologies { get; init; } = [];
    public string Url { get; init; } = "";
}

public sealed record LanguageEntry
{
    public string Language { get; init; } = "";
    /// <summary>As the user puts it, such as "Native" or "Professional working".</summary>
    public string Level { get; init; } = "";
}
