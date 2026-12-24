using System.Globalization;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace LeaveNow.Infrastructure.Tailoring;

public sealed class QuestPdfResumeRenderer : IResumeRenderer
{
    private const int MaxPages = 2;
    private const string FontFamily = "Liberation Serif";
    private const float BodySize = 10.5f;
    private const string RangeDash = "–";
    private const string PersonalProject = "Personal project";

    private static readonly Lazy<bool> FontsRegistered = new(() =>
    {
        var assembly = typeof(QuestPdfResumeRenderer).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("LeaveNow.Fonts.", StringComparison.Ordinal)))
        {
            FontManager.RegisterFontFromEmbeddedResource(assembly, name);
        }
        return true;
    });

    public byte[] Render(ResumeDocument resume)
    {
        _ = FontsRegistered.Value;
        var pdf = RenderOnce(resume);
        if (PageCount(pdf) <= MaxPages)
        {
            return pdf;
        }

        foreach (var shorter in resume.Shortened())
        {
            pdf = RenderOnce(shorter);
            if (PageCount(pdf) <= MaxPages)
            {
                break;
            }
        }
        return pdf;
    }

    public byte[] RenderCoverLetter(CoverLetter letter, DateOnly date)
    {
        _ = FontsRegistered.Value;
        return Document.Create(container => container.Page(page =>
        {
            Page(page);
            page.Content().Column(column =>
            {
                Header(column, letter.Contact);
                column.Item().PaddingTop(18).Text(date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture));
                column.Item().PaddingTop(14).Text(CoverLetter.Greeting);
                foreach (var paragraph in letter.Paragraphs)
                {
                    column.Item().PaddingTop(10).Text(paragraph).Justify();
                }

                column.Item().PaddingTop(14).Text(CoverLetter.SignOff);
                column.Item().Text(letter.Contact.FullName.Trim());
            });
        })).GeneratePdf();
    }

    private static int PageCount(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    private static byte[] RenderOnce(ResumeDocument resume) =>
        Document.Create(container => container.Page(page =>
        {
            Page(page);
            page.Content().Column(column =>
            {
                Header(column, resume.Contact);

                if (!string.IsNullOrWhiteSpace(resume.Summary))
                {
                    Heading(column, "SUMMARY");
                    column.Item().Text(resume.Summary);
                }

                Section(column, "WORK EXPERIENCE", resume.Roles, (item, role) =>
                    Entry(item, role.Company, role.Title, Range(role.StartDate, role.EndDate), role.Bullets));

                Section(column, "EDUCATION", resume.Education, Education);

                Section(column, "PROJECTS", resume.Projects.Where(p => !p.IsHackathon).ToList(), ProjectEntry);

                // Dated hackathon results first, each with its project, then the one-line achievements as one bullet list.
                var achievements = resume.Projects.Where(p => p.IsHackathon)
                    .Select(project => (Action<ColumnDescriptor>)(item => ProjectEntry(item, project)))
                    .ToList();
                if (resume.Achievements.Count > 0)
                {
                    achievements.Add(item =>
                    {
                        foreach (var line in resume.Achievements)
                        {
                            Bullet(item.Item(), text => text.Span(line));
                        }
                    });
                }

                Section(column, "ACHIEVEMENTS", achievements, (item, entry) => entry(item));

                Skills(column, resume.Skills, resume.Languages);

                if (resume.Certifications.Count > 0)
                {
                    Heading(column, "CERTIFICATIONS");
                    foreach (var line in resume.Certifications)
                    {
                        Bullet(column.Item(), text => text.Span(line));
                    }
                }
            });
        })).GeneratePdf();

    private static void Page(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.MarginTop(2.1f, Unit.Centimetre);
        page.MarginBottom(1.6f, Unit.Centimetre);
        page.MarginHorizontal(1.75f, Unit.Centimetre);
        page.DefaultTextStyle(style => style.FontFamily(FontFamily).FontSize(BodySize).LineHeight(1.05f));
    }

    private static void Header(ColumnDescriptor column, ContactInfo contact)
    {
        column.Item().AlignCenter().Text(contact.FullName).FontSize(14).Bold();
        if (!string.IsNullOrWhiteSpace(contact.Location))
        {
            column.Item().AlignCenter().Text(contact.Location.Trim());
        }

        var reach = Joined($" {RangeDash} ", contact.Phone, contact.Email);
        if (reach.Length > 0)
        {
            column.Item().AlignCenter().Text(reach);
        }
    }

    private static void Heading(ColumnDescriptor column, string title) =>
        column.Item().PaddingTop(9).PaddingBottom(1).Text(title).FontSize(11.5f).Bold().Underline();

    private static void Section<T>(ColumnDescriptor column, string title, IReadOnlyList<T> items, Action<ColumnDescriptor, T> entry)
    {
        if (items.Count == 0)
        {
            return;
        }

        column.Item().PreventPageBreak().Column(block =>
        {
            Heading(block, title);
            entry(block, items[0]);
        });
        foreach (var current in items.Skip(1))
        {
            column.Item().PaddingTop(5).PreventPageBreak().Column(item => entry(item, current));
        }
    }

    private static void Entry(ColumnDescriptor column, string name, string subtitle, string dates, IEnumerable<string> bullets)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            column.Item().Text(name.Trim()).Bold();
        }

        if (!string.IsNullOrWhiteSpace(subtitle) || dates.Length > 0)
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text(subtitle.Trim()).Italic();
                if (dates.Length > 0)
                {
                    row.AutoItem().PaddingLeft(12).Text(dates).Italic();
                }
            });
        }

        foreach (var bullet in bullets)
        {
            Bullet(column.Item(), text => text.Span(bullet));
        }
    }

    private static void Skills(ColumnDescriptor column, IReadOnlyList<SkillGroup> groups, IReadOnlyList<LanguageEntry> languages)
    {
        var spoken = SpokenLanguages(languages);
        if (groups.Count == 0 && spoken.Length == 0)
        {
            return;
        }

        column.Item().PreventPageBreak().Column(block =>
        {
            Heading(block, "SKILLS");
            foreach (var group in groups)
            {
                Bullet(block.Item(), text =>
                {
                    if (group.Name.Length > 0)
                    {
                        text.Span($"{group.Name}: ").Bold();
                    }
                    text.Span(string.Join(", ", group.Skills));
                });
            }

            if (spoken.Length > 0)
            {
                Bullet(block.Item(), text =>
                {
                    text.Span("Languages: ").Bold();
                    text.Span(spoken);
                });
            }
        });
    }

    private static void Bullet(IContainer container, Action<TextDescriptor> content) =>
        container.Row(row =>
        {
            row.ConstantItem(18).Text("•");
            row.RelativeItem().Text(content);
        });

    private static void ProjectEntry(ColumnDescriptor item, ResumeProject project) =>
        Entry(item, project.Title, ProjectSubtitle(project), project.Year, ProjectBullets(project));

    private static string ProjectSubtitle(ResumeProject project) =>
        project.IsHackathon ? project.Subtitle
        : project.IsWork ? project.Organization.Trim()
        : PersonalProject;

    private static IEnumerable<string> ProjectBullets(ResumeProject project)
    {
        if (!string.IsNullOrWhiteSpace(project.Description))
        {
            yield return project.Description.Trim();
        }
        if (!string.IsNullOrWhiteSpace(project.Url))
        {
            yield return project.Url.Trim();
        }
    }

    private static void Education(ColumnDescriptor item, EducationEntry entry)
    {
        var qualification = entry.Qualification.Trim();
        var details = DetailBullets(entry.Details);
        if (!string.IsNullOrWhiteSpace(entry.Cgpa))
        {
            var cgpa = $"CGPA: {entry.Cgpa.Trim()}";
            qualification = Joined(" | ", qualification, cgpa);
            // Older profiles may already have the same score in Details.
            details = details.Where(line => !line.Equals(cgpa, StringComparison.OrdinalIgnoreCase));
        }
        Entry(item, entry.Institution, qualification, ClassOf(entry.EndDate), details);
    }

    private static IEnumerable<string> DetailBullets(string text) =>
        text.Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string SpokenLanguages(IReadOnlyList<LanguageEntry> languages)
    {
        var phrases = languages
            .Where(l => !string.IsNullOrWhiteSpace(l.Language))
            .GroupBy(l => l.Level.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var names = group.Select(l => l.Language.Trim()).ToList();
                var list = names.Count == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";
                return group.Key.Length == 0 ? list : $"{group.Key} in {list}";
            });
        return string.Join("; ", phrases);
    }

    private static string ClassOf(string end)
    {
        var value = end.Trim();
        return value.Length >= 4 && int.TryParse(value[..4], CultureInfo.InvariantCulture, out var year) ? $"Class of {year}" : "";
    }

    private static string Range(string start, string end) => Joined($" {RangeDash} ", Date(start), Date(end));

    private static string Date(string text)
    {
        var value = text.Trim();
        return DateTime.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)
            : value;
    }

    private static string Joined(string separator, params string[] parts) =>
        string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part.Trim()));
}
