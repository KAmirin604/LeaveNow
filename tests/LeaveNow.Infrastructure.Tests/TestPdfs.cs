using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LeaveNow.Infrastructure.Tests;

/// <summary>Builds small real PDFs in memory so PDF tests need no fixture files.</summary>
public static class TestPdfs
{
    static TestPdfs() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] WithLines(params string[] lines) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.Content().Column(column =>
            {
                foreach (var line in lines)
                {
                    column.Item().Text(line);
                }
            });
        })).GeneratePdf();

    public static byte[] Blank() =>
        Document.Create(container => container.Page(page => page.Content().Text(""))).GeneratePdf();

    public static readonly string[] SampleResume =
    [
        "Aisha Rahman",
        "aisha@example.com | +60 12-345 6789 | Kuala Lumpur",
        "Senior Software Engineer, Acme Sdn Bhd (2021-03 to Present)",
        "- Built a payments API in ASP.NET Core serving 2 million requests a day",
        "- Led a team of four engineers",
        "Skills: C#, .NET, React, SQL Server",
    ];
}
