using LeaveNow.Core.Tailoring;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace LeaveNow.Infrastructure.Tailoring;

/// <summary>
/// One plain single-column template that job-site parsers read cleanly: one font, no images, tables or colour
/// (decision 7). Shortens the resume until it fits on two pages.
/// </summary>
public sealed class QuestPdfResumeRenderer : IResumeRenderer
{
    private const int MaxPages = 2;

    public byte[] Render(ResumeDocument resume)
    {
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
            page.Margin(1.8f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(10.5f).LineHeight(1.2f));
            page.Content().Column(column =>
            {
                column.Spacing(4);
                Header(column, resume);

                if (!string.IsNullOrWhiteSpace(resume.Summary))
                {
                    Heading(column, "Summary");
                    column.Item().Text(resume.Summary);
                }

                if (resume.Skills.Count > 0)
                {
                    Heading(column, "Skills");
                    column.Item().Text(string.Join(", ", resume.Skills.SelectMany(group => group.Skills)));
                }

                if (resume.Roles.Count > 0)
                {
                    Heading(column, "Experience");
                    foreach (var role in resume.Roles)
                    {
                        column.Item().PaddingTop(2).Text(text =>
                        {
                            text.Span(role.Title).Bold();
                            text.Span($", {role.Company}");
                        });
                        var details = Joined(" | ", role.Location, Dates(role.StartDate, role.EndDate));
                        if (details.Length > 0)
                        {
                            column.Item().Text(details).Italic();
                        }
                        foreach (var bullet in role.Bullets)
                        {
                            Bullet(column, bullet);
                        }
                    }
                }

                if (resume.Projects.Count > 0)
                {
                    Heading(column, "Projects");
                    foreach (var project in resume.Projects)
                    {
                        column.Item().PaddingTop(2).Text(text =>
                        {
                            text.Span(project.Name).Bold();
                            if (!string.IsNullOrWhiteSpace(project.Url))
                            {
                                text.Span($" ({project.Url})");
                            }
                        });
                        if (!string.IsNullOrWhiteSpace(project.Description))
                        {
                            column.Item().Text(project.Description);
                        }
                        if (project.Technologies.Count > 0)
                        {
                            column.Item().Text($"Technologies: {string.Join(", ", project.Technologies)}");
                        }
                    }
                }

                if (resume.Education.Count > 0)
                {
                    Heading(column, "Education");
                    foreach (var entry in resume.Education)
                    {
                        column.Item().PaddingTop(2).Text(text =>
                        {
                            text.Span(entry.Qualification).Bold();
                            if (!string.IsNullOrWhiteSpace(entry.Institution))
                            {
                                text.Span(string.IsNullOrWhiteSpace(entry.Qualification) ? entry.Institution : $", {entry.Institution}");
                            }
                        });
                        var dates = Dates(entry.StartDate, entry.EndDate);
                        if (dates.Length > 0)
                        {
                            column.Item().Text(dates).Italic();
                        }
                        if (!string.IsNullOrWhiteSpace(entry.Details))
                        {
                            column.Item().Text(entry.Details);
                        }
                    }
                }

                ListSection(column, "Certifications", resume.Certifications);
                ListSection(column, "Achievements", resume.Achievements);

                if (resume.Languages.Count > 0)
                {
                    Heading(column, "Languages");
                    column.Item().Text(string.Join(", ", resume.Languages.Select(language =>
                        string.IsNullOrWhiteSpace(language.Level) ? language.Language : $"{language.Language} ({language.Level})")));
                }
            });
        })).GeneratePdf();

    private static void Header(ColumnDescriptor column, ResumeDocument resume)
    {
        column.Item().Text(resume.Contact.FullName).FontSize(18).Bold();
        var contact = Joined(" | ", resume.Contact.Email, resume.Contact.Phone, resume.Contact.Location, resume.Contact.LinkedInUrl);
        if (contact.Length > 0)
        {
            column.Item().Text(contact);
        }
    }

    private static void Heading(ColumnDescriptor column, string title) =>
        column.Item().PaddingTop(8).BorderBottom(0.5f).PaddingBottom(2).Text(title).FontSize(12.5f).Bold();

    private static void Bullet(ColumnDescriptor column, string text) =>
        column.Item().PaddingLeft(10).Text($"• {text}");

    private static void ListSection(ColumnDescriptor column, string title, IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }
        Heading(column, title);
        foreach (var item in items)
        {
            Bullet(column, item);
        }
    }

    private static string Dates(string start, string end) => Joined(" to ", start, end);

    private static string Joined(string separator, params string[] parts) =>
        string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part.Trim()));
}
