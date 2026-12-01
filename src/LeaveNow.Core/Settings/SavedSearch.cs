using LeaveNow.Core.Jobs;
using LeaveNow.Core.Validation;

namespace LeaveNow.Core.Settings;

public class SavedSearch
{
    public int Id { get; set; }
    public string Keywords { get; set; } = "";
    public string Location { get; set; } = "";
    public bool IncludeLinkedIn { get; set; } = true;
    public bool IncludeJobStreet { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public void Normalize()
    {
        Keywords = Keywords.Trim();
        Location = Location.Trim();
    }

    public bool Includes(JobSource site) => site switch
    {
        JobSource.LinkedIn => IncludeLinkedIn,
        JobSource.JobStreet => IncludeJobStreet,
        _ => false,
    };

    public ValidationErrors Validate()
    {
        var errors = new ValidationErrors();
        if (string.IsNullOrWhiteSpace(Keywords))
        {
            errors.Add("keywords", "Enter at least one keyword.");
        }
        else if (Keywords.Length > 200)
        {
            errors.Add("keywords", "Keep keywords under 200 characters.");
        }
        if (!IncludeLinkedIn && !IncludeJobStreet)
        {
            errors.Add("sites", "Pick LinkedIn, JobStreet or both.");
        }
        return errors;
    }
}
