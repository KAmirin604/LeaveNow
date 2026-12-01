using LeaveNow.Core.Profiles;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LeaveNow.Infrastructure.Resumes;

public static class PdfText
{
    private const int MinimumUsefulLength = 50;

    /// <exception cref="ResumeParseException">Not a PDF, or no extractable text.</exception>
    public static string Extract(byte[] pdf)
    {
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(pdf);
        }
        catch (Exception ex)
        {
            throw new ResumeParseException("That file isn't a readable PDF.", ex);
        }

        using (document)
        {
            var text = string.Join("\n\n", document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page))).Trim();
            if (text.Length < MinimumUsefulLength)
            {
                throw new ResumeParseException(
                    "No text found in the PDF. If it's a scanned image, export your resume from Word or Google Docs as a PDF and upload that instead.");
            }
            return text;
        }
    }
}
