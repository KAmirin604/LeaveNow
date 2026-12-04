using System.Globalization;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace LeaveNow.Infrastructure.Tailoring;

/// <summary>
/// One fixed template laid out like the user's own resume (decision 7): a compact single column in Liberation Serif,
/// a centred header, and underlined capital headings for summary, work experience, prototypes and hackathons,
/// education, skills and other. No images, tables or colour, so job-site parsers read it cleanly. Shortens the
/// resume until it fits on two pages.
/// </summary>
public sealed class QuestPdfResumeRenderer : IResumeRenderer
{
    private const int MaxPages = 2;
    private const string FontFamily = "Liberation Serif";
    private const float BodySize = 10.5f;
    private const string RangeDash = "–";

    // The font ships inside this assembly so a PDF looks the same on any machine, whatever fonts it has installed.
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

    private static int PageCount(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    private static byte[] RenderOnce(ResumeDocument resume) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginTop(2.1f, Unit.Centimetre);
            page.MarginBottom(1.6f, Unit.Centimetre);
            page.MarginHorizontal(1.75f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontFamily(FontFamily).FontSize(BodySize).LineHeight(1.05f));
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

                Section(column, "PROTOTYPES & HACKATHONS", resume.Projects, (item, project) =>
                    Entry(item, project.Title, project.Subtitle, project.Year, ProjectBullets(project)));

                Section(column, "EDUCATION", resume.Education, (item, entry) =>
                    Entry(item, entry.Institution, entry.Qualification, ClassOf(entry.EndDate), Lines(entry.Details)));

                Skills(column, resume.Skills, resume.Languages);

                var other = resume.Certifications.Concat(resume.Achievements).ToList();
                if (other.Count > 0)
                {
                    Heading(column, "OTHER");
                    foreach (var line in other)
                    {
                        Bullet(column.Item(), text => text.Span(line));
                    }
                }
            });
        })).GeneratePdf();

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

        Heading(column, title);
        var first = true;
        foreach (var current in items)
        {
            column.Item().PaddingTop(first ? 0 : 5).Column(item => entry(item, current));
            first = false;
        }
    }

    /// <summary>A bold name; then an italic line with the role or placement on the left and the dates on the right; then bullets.</summary>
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

        Heading(column, "SKILLS");
        foreach (var group in groups)
        {
            Bullet(column.Item(), text =>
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
            Bullet(column.Item(), text =>
            {
                text.Span("Languages: ").Bold();
                text.Span(spoken);
            });
        }
    }

    /// <summary>A "•" with the text hanging beside it, so wrapped lines line up under the first word.</summary>
    private static void Bullet(IContainer container, Action<TextDescriptor> content) =>
        container.Row(row =>
        {
            row.ConstantItem(18).Text("•");
            row.RelativeItem().Text(content);
        });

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

    /// <summary>Education details are one string in the profile; each ";" or line break starts a bullet.</summary>
    private static IEnumerable<string> Lines(string text) =>
        text.Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// "Proficient in Malay and English": languages sharing a level make one phrase, in profile order. The level is the
    /// profile's own word, so the line never claims more than the profile says.
    /// </summary>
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

    /// <summary>"Class of 2024" from an end date of "2024" or "2024-06"; nothing while still studying.</summary>
    private static string ClassOf(string end)
    {
        var value = end.Trim();
        return value.Length >= 4 && int.TryParse(value[..4], CultureInfo.InvariantCulture, out var year) ? $"Class of {year}" : "";
    }

    /// <summary>"March 2024 – Present" from "2024-03" and "Present"; a year alone stays a year.</summary>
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
