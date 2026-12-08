using LeaveNow.Core.Applying;

namespace LeaveNow.Infrastructure.Sites;

public enum ApplyStepKind
{
    /// <summary>A step to fill, possibly with no fields at all, ended by Next or Review.</summary>
    Questions,
    /// <summary>The step with Submit. A one-page form also has its fields here, filled before the review is checked.</summary>
    Review,
    Success,
    /// <summary>Anything else: never filled and never taken for success.</summary>
    Unrecognised,
}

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
    /// <summary>JobStreet's "Write a cover letter" choice.</summary>
    WriteCoverLetter,
}

/// <summary>Which cover letter choice a step has ticked.</summary>
public enum CoverLetterChoice
{
    LeftOut,
    Written,
    /// <summary>An upload, or nothing ticked.</summary>
    Other,
}

/// <param name="AttachedResume">The resume file name the application will carry.</param>
/// <param name="Answered">JobStreet's "You answered N out of M": N, or null where the site shows no count.</param>
/// <param name="Questions">M of the same count.</param>
public sealed record ReviewFacts(string? AttachedResume, int? Answered = null, int? Questions = null, bool IncludesCoverLetter = false);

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
    /// <summary>The step's cover letter choice; null when the step offers none.</summary>
    public CoverLetterChoice? CoverLetter { get; init; }
    /// <summary>Set on the review step only.</summary>
    public ReviewFacts? Review { get; init; }

    public static ApplyPage Unrecognised(string why) => new() { Kind = ApplyStepKind.Unrecognised, Problem = why };

    public static ApplyPage Success(string signature) => new() { Kind = ApplyStepKind.Success, Signature = signature };
}
