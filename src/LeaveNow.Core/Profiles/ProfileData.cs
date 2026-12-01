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
    public List<string> Skills { get; init; } = [];
    public List<WorkRole> Roles { get; init; } = [];
    public List<EducationEntry> Education { get; init; } = [];
    public List<ProjectEntry> Projects { get; init; } = [];
    public List<string> Certifications { get; init; } = [];
    public List<string> Achievements { get; init; } = [];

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
    public string StartDate { get; init; } = "";
    public string EndDate { get; init; } = "";
    public string Details { get; init; } = "";
}

public sealed record ProjectEntry
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Technologies { get; init; } = [];
}
