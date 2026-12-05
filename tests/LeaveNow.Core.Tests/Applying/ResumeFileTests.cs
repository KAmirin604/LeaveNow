using LeaveNow.Core.Applying;

namespace LeaveNow.Core.Tests.Applying;

public class ResumeFileTests
{
    [Theory]
    [InlineData("Aisha Rahman", "Aisha_Rahman_Resume.pdf")]
    [InlineData("Aisha binti Abdul Rahman", "Aisha_Rahman_Resume.pdf")]
    [InlineData("  Wei-Ling  Tan ", "Wei_Tan_Resume.pdf")]
    [InlineData("Prince", "Prince_Resume.pdf")]
    [InlineData("", "Resume.pdf")]
    public void The_upload_name_is_first_and_last_name_then_resume(string fullName, string uploadName)
    {
        var resume = ResumeFile.For(@"C:\data\resumes\42.pdf", fullName);

        Assert.Equal((@"C:\data\resumes\42.pdf", uploadName), (resume.Path, resume.UploadName));
    }
}
