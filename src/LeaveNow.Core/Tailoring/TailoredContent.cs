namespace LeaveNow.Core.Tailoring;

/// <summary>
/// What Claude chooses and rewords for one job (milestone 5 decision 3). Every hard fact (contact, companies, titles,
/// dates, education, language levels) is left out on purpose: <see cref="TailoredResumeBuilder"/> copies those from the
/// profile, so the only text Claude writes is the summary, the bullets and the project descriptions.
/// </summary>
/// <param name="Skills">Skill names in the order to show them. Names not in the profile are dropped.</param>
/// <param name="Certifications">Indices into the profile's certifications.</param>
/// <param name="Achievements">Indices into the profile's achievements.</param>
/// <param name="CoverLetter">
/// The cover letter's body, paragraphs separated by a blank line, without greeting or sign-off. Empty for content
/// tailored before cover letters existed.
/// </param>
public sealed record TailoredContent(
    string Summary,
    List<string> Skills,
    List<TailoredRole> Roles,
    List<TailoredProject> Projects,
    List<int> Certifications,
    List<int> Achievements,
    string CoverLetter = "");

/// <param name="RoleIndex">Index into the profile's roles.</param>
public sealed record TailoredRole(int RoleIndex, List<TailoredBullet> Bullets);

/// <param name="Sources">Indices into the role's own bullets in the profile that this line rests on.</param>
public sealed record TailoredBullet(string Text, List<int> Sources);

/// <param name="ProjectIndex">Index into the profile's projects.</param>
public sealed record TailoredProject(int ProjectIndex, string Description);
