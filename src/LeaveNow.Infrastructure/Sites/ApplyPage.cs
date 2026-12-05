using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

public enum ApplyStepKind
{
    /// <summary>A step to fill, possibly with no fields at all, ended by Next or Review.</summary>
    Questions,
    /// <summary>The last step, with Submit.</summary>
    Review,
    /// <summary>The page after a submitted application.</summary>
    Success,
    /// <summary>Anything else: never filled and never taken for success.</summary>
    Unrecognised,
}

/// <summary>The controls the loop presses. The adapter knows each one's selector.</summary>
public enum FormButton
{
    Next,
    Review,
    Submit,
    Close,
    /// <summary>LinkedIn's "Follow {Company}" checkbox on the review step.</summary>
    FollowCompany,
    /// <summary>JobStreet's "Don't include a cover letter" choice.</summary>
    NoCoverLetter,
}

/// <summary>What the review step shows back, checked before Submit (milestone 6b decision 3).</summary>
/// <param name="AttachedResume">The resume file name the application will carry.</param>
/// <param name="Answered">JobStreet's "You answered N out of M": N, or null where the site shows no count.</param>
/// <param name="Questions">M of the same count.</param>
/// <param name="IncludesCoverLetter">JobStreet's saved cover letter is addressed to another employer (decision 7).</param>
public sealed record ReviewFacts(string? AttachedResume, int? Answered = null, int? Questions = null, bool IncludesCoverLetter = false);

/// <summary>
/// One step of an apply form as a site parser read it (milestone 6b decision 2): its kind, its fields with handles the
/// adapter finds again, the buttons present, and what stops it.
/// </summary>
public sealed record ApplyPage
{
    public required ApplyStepKind Kind { get; init; }
    /// <summary>Differs from step to step, so a press of Next that leaves it unchanged means the step was refused.</summary>
    public string Signature { get; init; } = "";
    public FormStep Step { get; init; } = new();
    public IReadOnlySet<FormButton> Buttons { get; init; } = new HashSet<FormButton>();
    /// <summary>A validation error the step shows, or why the page is unrecognised. Null when nothing stops it.</summary>
    public string? Problem { get; init; }
    /// <summary>Presses that put the page in the state decision 7 wants, such as unticking Follow. Empty once it is.</summary>
    public IReadOnlyList<FormButton> Corrections { get; init; } = [];
    /// <summary>Set on the review step only.</summary>
    public ReviewFacts? Review { get; init; }

    public static ApplyPage Unrecognised(string why) => new() { Kind = ApplyStepKind.Unrecognised, Problem = why };

    public static ApplyPage Success(string signature) => new() { Kind = ApplyStepKind.Success, Signature = signature };
}
