using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Resumes;

namespace LeaveNow.Infrastructure.Tests.Resumes;

public class PdfTextTests
{
    [Fact]
    public void Extracts_text_from_a_text_pdf()
    {
        var text = PdfText.Extract(TestPdfs.WithLines(TestPdfs.SampleResume));

        Assert.Contains("Aisha Rahman", text);
        Assert.Contains("Senior Software Engineer, Acme Sdn Bhd", text);
        Assert.Contains("Led a team of four engineers", text);
    }

    [Fact]
    public void Throws_a_user_readable_error_when_the_pdf_has_no_text()
    {
        var error = Assert.Throws<ResumeParseException>(() => PdfText.Extract(TestPdfs.Blank()));

        Assert.Contains("No text found", error.Message);
    }

    [Fact]
    public void Throws_a_user_readable_error_for_a_file_that_is_not_a_pdf()
    {
        var error = Assert.Throws<ResumeParseException>(() => PdfText.Extract("hello, not a pdf"u8.ToArray()));

        Assert.Contains("isn't a readable PDF", error.Message);
    }
}
