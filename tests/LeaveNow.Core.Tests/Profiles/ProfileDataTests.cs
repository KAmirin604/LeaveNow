using LeaveNow.Core.Profiles;

namespace LeaveNow.Core.Tests.Profiles;

public class ProfileDataTests
{
    private static ProfileData Valid() => new()
    {
        Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com" },
        Roles = [new WorkRole { Title = "Software Engineer", Company = "Acme Sdn Bhd" }],
    };

    [Fact]
    public void Valid_profile_has_no_errors()
    {
        Assert.True(Valid().Validate().IsValid);
    }

    [Fact]
    public void Requires_full_name()
    {
        var profile = Valid() with { Contact = new ContactInfo { FullName = " " } };

        Assert.Contains("contact.fullName", profile.Validate().Keys);
    }

    [Fact]
    public void Rejects_email_without_at_sign_but_allows_empty_email()
    {
        Assert.Contains("contact.email", (Valid() with { Contact = new ContactInfo { FullName = "A", Email = "nope" } }).Validate().Keys);
        Assert.True((Valid() with { Contact = new ContactInfo { FullName = "A", Email = "" } }).Validate().IsValid);
    }

    [Fact]
    public void Each_role_needs_title_and_company()
    {
        var profile = Valid() with { Roles = [new WorkRole { Title = "Dev", Company = "Acme" }, new WorkRole()] };

        var errors = profile.Validate();

        Assert.Contains("roles[1].title", errors.Keys);
        Assert.Contains("roles[1].company", errors.Keys);
        Assert.DoesNotContain("roles[0].title", errors.Keys);
    }
}
