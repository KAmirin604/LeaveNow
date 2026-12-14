using LeaveNow.Core.Tailoring;

namespace LeaveNow.Infrastructure.Tailoring;

public class TailoredResume
{
    public int Id { get; set; }
    public int JobPostingId { get; set; }
    public required TailoredContent Content { get; set; }
    /// <summary>Absolute path of the rendered PDF, <c>data/resumes/{jobId}.pdf</c>.</summary>
    public required string PdfPath { get; set; }
    /// <summary>Absolute path of the cover letter PDF, <c>data/resumes/{jobId}-cover-letter.pdf</c>; null when the content has no cover letter.</summary>
    public string? CoverLetterPdfPath { get; set; }
    /// <summary>True when the verifier found no unsupported claim.</summary>
    public bool Verified { get; set; }
    public List<string> UnsupportedClaims { get; set; } = [];
    /// <summary>What the user asked to change in this resume from Telegram, oldest first; every later tailoring follows them.</summary>
    public List<string> Notes { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>When the PDF went to Telegram; null until it did. The cover letter goes only when /coverletter asks for it.</summary>
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>The resume message's Telegram ID, so its Cancel button can come off once the job finishes.</summary>
    public int? TelegramMessageId { get; set; }
}
