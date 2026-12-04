using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class ProfileAndSettingsPersistenceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task Profile_data_round_trips_through_the_json_column()
    {
        await using (var db = _db.Create())
        {
            db.Profiles.Add(new UserProfile
            {
                Data = new ProfileData
                {
                    Contact = new ContactInfo { FullName = "Aisha Rahman" },
                    Skills = [new Skill("C#", 6, SkillLevel.Expert), new Skill("React")],
                    Languages = [new LanguageEntry { Language = "Malay", Level = "Native" }],
                    Roles = [new WorkRole { Title = "Engineer", Company = "Acme", Bullets = ["Built X", "Led Y"] }],
                },
                OriginalResumePath = @"C:\data\resumes\original.pdf",
            });
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Profiles.SingleAsync();

        Assert.Equal(UserProfile.SingletonId, saved.Id);
        Assert.Equal("Aisha Rahman", saved.Data.Contact.FullName);
        Assert.Equal([new Skill("C#", 6, SkillLevel.Expert), new Skill("React")], saved.Data.Skills);
        Assert.Equal("Native", saved.Data.Languages.Single().Level);
        Assert.Equal(["Built X", "Led Y"], saved.Data.Roles.Single().Bullets);
        Assert.Equal(@"C:\data\resumes\original.pdf", saved.OriginalResumePath);
    }

    [Fact]
    public async Task Achievements_round_trip_through_the_json_column()
    {
        await using (var db = _db.Create())
        {
            db.Profiles.Add(new UserProfile
            {
                Data = new ProfileData { Achievements = ["Represented Malaysia in League of Legends at the Asian Games"] },
            });
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Profiles.SingleAsync();

        Assert.Equal(["Represented Malaysia in League of Legends at the Asian Games"], saved.Data.Achievements);
    }

    [Fact]
    public async Task A_profile_saved_before_milestone_5_loads_with_plain_string_skills_as_names()
    {
        await using (var db = _db.Create())
        {
            const string legacyJson = """
                {"contact":{"fullName":"Aisha Rahman"},"summary":"","skills":["C#"],"roles":[],"education":[],"projects":[],"certifications":["AWS SAA"]}
                """;
            await db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "Profiles" ("Id", "Data", "UpdatedAt") VALUES (1, CAST({0} AS jsonb), now())""",
                legacyJson);
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Profiles.SingleAsync();

        Assert.Equal("Aisha Rahman", saved.Data.Contact.FullName);
        Assert.Equal(["AWS SAA"], saved.Data.Certifications);
        Assert.Empty(saved.Data.Achievements);
        Assert.Equal([new Skill("C#")], saved.Data.Skills);
        Assert.Empty(saved.Data.Languages);
        Assert.Equal("", saved.Data.OtherFacts);
    }

    [Fact]
    public async Task Replacing_profile_data_is_saved()
    {
        await using (var db = _db.Create())
        {
            db.Profiles.Add(new UserProfile { Data = new ProfileData { Summary = "Old" } });
            await db.SaveChangesAsync();
        }
        await using (var db = _db.Create())
        {
            var profile = await db.Profiles.SingleAsync();
            profile.Data = profile.Data with { Summary = "New" };
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        Assert.Equal("New", (await fresh.Profiles.SingleAsync()).Data.Summary);
    }

    [Fact]
    public async Task Preferences_lists_round_trip()
    {
        await using (var db = _db.Create())
        {
            db.Preferences.Add(new JobPreferences { ExcludedCompanies = ["Acme"], BannedKeywords = ["Intern", "Unpaid"], AllowOnSite = false });
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Preferences.SingleAsync();

        Assert.Equal(JobPreferences.SingletonId, saved.Id);
        Assert.Equal(["Acme"], saved.ExcludedCompanies);
        Assert.Equal(["Intern", "Unpaid"], saved.BannedKeywords);
        Assert.False(saved.AllowOnSite);
    }

    [Fact]
    public async Task Saved_searches_get_generated_ids()
    {
        await using var db = _db.Create();
        db.SavedSearches.AddRange(new SavedSearch { Keywords = "React" }, new SavedSearch { Keywords = ".NET" });
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.SavedSearches.Select(s => s.Id).Distinct().CountAsync());
    }

    [Fact]
    public async Task Answer_bank_rejects_the_same_normalized_question_twice()
    {
        await using var db = _db.Create();
        var first = new AnswerBankEntry { Answer = "1 month" };
        first.SetQuestion("Notice period?");
        var second = new AnswerBankEntry { Answer = "2 months" };
        second.SetQuestion("notice period *");
        db.AnswerBank.Add(first);
        await db.SaveChangesAsync();

        db.AnswerBank.Add(second);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
